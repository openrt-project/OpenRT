using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class ChartIdentityTests
    {
        private const string WorkedTimingPointsHex =
            "82a3011a001e848002f9578004fb3fc9999999999999a4011a06422c4002f955a00382030405f5";

        private const string WorkedPlayMapHex =
            "a901f9450002861a004c4b401a002625a01a002625a0001a004c4b401a00989680" +
            "034610110d100c0a044600000000010205811a007a120006410207811a01c9c380" +
            "08811a01312d0009816b68656c6c6f20776f726c64";

        private const string ExpectedWorkedIdentity =
            "3af1cd7973458c04fc1216f0798fd1095ab76db2a4f9a0091c75263f9936c5cf";

        private static byte[] EncodeWorkedTimingPoints() => DeterministicCbor.Encode(WriteWorkedTimingPoints);

        private static byte[] EncodeWorkedPlayMap(long secondDeltaTicks = 2500000, double overallDifficulty = 5.0) =>
            DeterministicCbor.Encode(w => WriteWorkedPlayMap(w, secondDeltaTicks, overallDifficulty));

        private static void WriteWorkedTimingPoints(CborWriter w) => WriteWorkedTimingPoints(w, 90.0);

        private static void WriteWorkedTimingPoints(CborWriter w, double secondBpm)
        {
            w.WriteStartArray(2);
            w.WriteStartMap(3);
            w.WriteUInt64(1); w.WriteInt64(2000000);
            w.WriteUInt64(2); DeterministicCbor.WriteFiniteDouble(w, 120.0);
            w.WriteUInt64(4); DeterministicCbor.WriteFiniteDouble(w, 0.19999999999999998);
            w.WriteEndMap();

            w.WriteStartMap(4);
            w.WriteUInt64(1); w.WriteInt64(105000000);
            w.WriteUInt64(2); DeterministicCbor.WriteFiniteDouble(w, secondBpm);
            w.WriteUInt64(3); w.WriteStartArray(2); w.WriteUInt64(3); w.WriteUInt64(4); w.WriteEndArray();
            w.WriteUInt64(5); w.WriteBoolean(true);
            w.WriteEndMap();
            w.WriteEndArray();
        }

        private static void WriteWorkedPlayMap(CborWriter w, long secondDeltaTicks = 2500000, double overallDifficulty = 5.0)
        {
            byte[] noteKeys =
            {
                FormatKeys.FromRhythmTyper("j"),
                FormatKeys.FromRhythmTyper("k"),
                FormatKeys.FromRhythmTyper("f"),
                FormatKeys.FromRhythmTyper("j"),
                FormatKeys.FromRhythmTyper("d"),
                FormatKeys.FromRhythmTyper("a")
            };

            w.WriteStartMap(9);
            w.WriteUInt64(1); DeterministicCbor.WriteFiniteDouble(w, overallDifficulty);
            w.WriteUInt64(2);
            w.WriteStartArray(6);
            w.WriteInt64(5000000);
            w.WriteInt64(secondDeltaTicks);
            w.WriteInt64(2500000);
            w.WriteInt64(0);
            w.WriteInt64(5000000);
            w.WriteInt64(10000000);
            w.WriteEndArray();
            w.WriteUInt64(3); w.WriteByteString(noteKeys);
            w.WriteUInt64(4); w.WriteByteString(new byte[] { 0, 0, 0, 0, 1, 2 });
            w.WriteUInt64(5); w.WriteStartArray(1); w.WriteUInt64(8000000); w.WriteEndArray();
            w.WriteUInt64(6); w.WriteByteString(new byte[] { 2 });
            w.WriteUInt64(7); w.WriteStartArray(1); w.WriteInt64(30000000); w.WriteEndArray();
            w.WriteUInt64(8); w.WriteStartArray(1); w.WriteUInt64(20000000); w.WriteEndArray();
            w.WriteUInt64(9); w.WriteStartArray(1); w.WriteTextString("hello world"); w.WriteEndArray();
            w.WriteEndMap();
        }

        private static byte[] EncodeWorkedMap(
            string title = "Example Song",
            string chartName = "Normal",
            double secondBpm = 90.0,
            long secondDeltaTicks = 2500000,
            bool includeExtraChartAndMetadata = false) => DeterministicCbor.Encode(w =>
        {
            w.WriteStartMap(includeExtraChartAndMetadata ? 12 : 11);
            w.WriteUInt64(0); w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray();
            w.WriteUInt64(1); w.WriteTextString(title);
            w.WriteUInt64(3); w.WriteTextString("Example Artist");
            w.WriteUInt64(5); w.WriteTextString("Example Mapper");
            w.WriteUInt64(8); w.WriteStartArray(2); w.WriteTextString("example"); w.WriteTextString("demo"); w.WriteEndArray();
            w.WriteUInt64(9); w.WriteTextString("english");
            w.WriteUInt64(12); w.WriteTextString("audio.ogg");
            w.WriteUInt64(13); w.WriteStartArray(1); w.WriteTextString("bg.png"); w.WriteEndArray();
            w.WriteUInt64(16); w.WriteInt64(200000000);
            w.WriteUInt64(17); WriteWorkedTimingPoints(w, secondBpm);
            w.WriteUInt64(18);
            w.WriteStartArray(includeExtraChartAndMetadata ? 2 : 1);
            w.WriteStartMap(includeExtraChartAndMetadata ? 5 : 2);
            w.WriteUInt64(1); w.WriteTextString(chartName);
            if (includeExtraChartAndMetadata)
            {
                w.WriteUInt64(2); w.WriteTextString("online-42");
                w.WriteUInt64(3); w.WriteTextString("chart-bg.png");
            }
            w.WriteUInt64(4); WriteWorkedPlayMap(w, secondDeltaTicks);
            if (includeExtraChartAndMetadata)
            {
                w.WriteUInt64(99); w.WriteTextString("unknown chart field");
            }
            w.WriteEndMap();

            if (includeExtraChartAndMetadata)
            {
                w.WriteStartMap(2);
                w.WriteUInt64(1); w.WriteTextString("Hard");
                w.WriteUInt64(4); WriteWorkedPlayMap(w, overallDifficulty: 7.5);
                w.WriteEndMap();
            }
            w.WriteEndArray();
            if (includeExtraChartAndMetadata)
            {
                w.WriteUInt64(99); w.WriteBoolean(true);
            }
            w.WriteEndMap();
        });

        [Test]
        public void OrtmWorkedExampleBytesAndChartIdentityMatchSpecification()
        {
            byte[] timingPoints = EncodeWorkedTimingPoints();
            byte[] playMap = EncodeWorkedPlayMap();
            byte[] mapCbor = EncodeWorkedMap();

            Assert.That(Convert.ToHexStringLower(timingPoints), Is.EqualTo(WorkedTimingPointsHex));
            Assert.That(Convert.ToHexStringLower(playMap), Is.EqualTo(WorkedPlayMapHex));

            string direct = ChartIdentity.Compute(timingPoints, playMap);
            Assert.That(direct, Is.EqualTo(ExpectedWorkedIdentity));
            Assert.That(direct.Length, Is.EqualTo(64));

            IReadOnlyList<string> extracted = ChartIdentity.ExtractChartIdentities(mapCbor);
            Assert.That(extracted, Is.EqualTo(new[] { ExpectedWorkedIdentity }));
        }

        [Test]
        public void MetadataChartRenameAndOtherChartsKeepIdentityUnchanged()
        {
            IReadOnlyList<string> identities = ChartIdentity.ExtractChartIdentities(
                EncodeWorkedMap(title: "Renamed Song", chartName: "Easy", includeExtraChartAndMetadata: true));

            Assert.That(identities, Has.Count.EqualTo(2));
            Assert.That(identities[0], Is.EqualTo(ExpectedWorkedIdentity));
            Assert.That(identities[1], Is.Not.EqualTo(ExpectedWorkedIdentity));
        }

        [Test]
        public void ChangingNoteTickOrTimingPointChangesIdentity()
        {
            string movedNote = ChartIdentity.ExtractChartIdentities(EncodeWorkedMap(secondDeltaTicks: 2500001))[0];
            string changedTempo = ChartIdentity.ExtractChartIdentities(EncodeWorkedMap(secondBpm: 91.0))[0];

            Assert.That(movedNote, Is.Not.EqualTo(ExpectedWorkedIdentity));
            Assert.That(changedTempo, Is.Not.EqualTo(ExpectedWorkedIdentity));
            Assert.That(movedNote, Is.Not.EqualTo(changedTempo));
        }

        [Test]
        public void ExtractChartIdentitiesHashesRawStoredBytesWithoutReencoding()
        {
            // Non-deterministic CBOR: key 18 written before 17, play keys 99 before 1, and 5.0 written as 64-bit float.
            var lax = new CborWriter(CborConformanceMode.Lax);
            lax.WriteStartMap(2);
            lax.WriteUInt64(18);
            lax.WriteStartArray(1);
            lax.WriteStartMap(2);
            lax.WriteUInt64(4);
            lax.WriteStartMap(2);
            lax.WriteUInt64(99); lax.WriteTextString("unknown-play-key");
            lax.WriteUInt64(1); lax.WriteEncodedValue(Convert.FromHexString("fb4014000000000000"));
            lax.WriteEndMap();
            lax.WriteUInt64(1); lax.WriteTextString("Normal");
            lax.WriteEndMap();
            lax.WriteEndArray();
            lax.WriteUInt64(17);
            WriteWorkedTimingPoints(lax);
            lax.WriteEndMap();

            byte[] nonCanonicalMap = lax.Encode();
            string nonCanonicalHash = ChartIdentity.ExtractChartIdentities(nonCanonicalMap)[0];

            // Re-encoding the exact play map canonically changes its stored bytes and therefore its identity.
            byte[] canonicalPlay = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(1); DeterministicCbor.WriteFiniteDouble(w, 5.0);
                w.WriteUInt64(99); w.WriteTextString("unknown-play-key");
                w.WriteEndMap();
            });
            string canonicalHash = ChartIdentity.Compute(EncodeWorkedTimingPoints(), canonicalPlay);

            Assert.That(nonCanonicalHash, Is.Not.EqualTo(canonicalHash));
        }

        [Test]
        public void ComputeHandlesPayloadsLargerThanStackBuffer()
        {
            byte[] largeTiming = new byte[5000];
            byte[] largePlay = new byte[6000];
            Array.Fill(largeTiming, (byte)0x42);
            Array.Fill(largePlay, (byte)0x24);

            byte[] combined = new byte[largeTiming.Length + largePlay.Length];
            Buffer.BlockCopy(largeTiming, 0, combined, 0, largeTiming.Length);
            Buffer.BlockCopy(largePlay, 0, combined, largeTiming.Length, largePlay.Length);

            string expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(combined));
            Assert.That(ChartIdentity.Compute(largeTiming, largePlay), Is.EqualTo(expected));
        }

        [Test]
        public void InvalidMapCborInputsThrowDescriptiveErrors()
        {
            byte[] missingTiming = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(1);
                w.WriteUInt64(18); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteEndMap();
            });
            Assert.That(
                () => ChartIdentity.ExtractChartIdentities(missingTiming),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_FIELD_INVALID"));

            byte[] missingPlay = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(17); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(18);
                w.WriteStartArray(1);
                w.WriteStartMap(1); w.WriteUInt64(1); w.WriteTextString("OnlyName"); w.WriteEndMap();
                w.WriteEndArray();
                w.WriteEndMap();
            });
            Assert.That(
                () => ChartIdentity.ExtractChartIdentities(missingPlay),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_ORTM_CHART_INVALID"));
        }
    }
}
