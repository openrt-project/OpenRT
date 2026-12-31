using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// Verifies every version folder under <c>OpenRT.Tests/Fixtures/Versions/replay/</c> (<c>docs/versions/replay.md</c>)
    /// and ensures numbered or unknown replay versions are refused without modifying files on disk.
    /// </summary>
    [TestFixture]
    public class ReplayVersionsTests
    {
        private string root = null!;

        [SetUp]
        public void SetUp() => root = Directory.CreateTempSubdirectory("openrt-replay-versions-").FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private static string[] VersionFolders()
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", "Versions", "replay");
                if (Directory.Exists(candidate))
                    return Directory.GetDirectories(candidate).Order(StringComparer.Ordinal).ToArray();
            }
            throw new DirectoryNotFoundException("ERR_REPLAY_EXAMPLES_MISSING: no replay version examples were found above the test directory.");
        }

        [Test]
        public void CurrentVersionExamplesRoundTripDeterministically()
        {
            string[] folders = VersionFolders();
            Assert.That(folders, Is.Not.Empty);

            bool sawCurrent = false;
            byte[] chartHash = Enumerable.Repeat((byte)0x5A, 32).ToArray();
            foreach (string folder in folders)
            {
                string folderVersion = Path.GetFileName(folder);
                var doc = JObject.Parse(File.ReadAllText(Path.Combine(folder, "examples.json")));
                string version = doc["version"]!.Value<string>()!;
                Assert.That(version, Is.EqualTo(folderVersion));

                if (!string.Equals(version, OrtrPackage.Version, StringComparison.Ordinal))
                {
                    foreach (JObject ex in doc["examples"]!.Children<JObject>())
                    {
                        byte[] legacyCbor = DeterministicCbor.Encode(w =>
                        {
                            w.WriteStartMap(4);
                            w.WriteUInt64(0); w.WriteTextString(version);
                            w.WriteUInt64(1); w.WriteUInt64(OrtrReplay.OriginOpenRt);
                            w.WriteUInt64(9); w.WriteUInt64(ex["ruleset"]!.Value<ulong>());
                            w.WriteUInt64(10);
                            if (ex["rulesVersion"]!.Type == JTokenType.Integer)
                                w.WriteUInt64(ex["rulesVersion"]!.Value<ulong>());
                            else
                                w.WriteTextString(ex["rulesVersion"]!.Value<string>()!);
                            w.WriteEndMap();
                        });
                        string legacyPath = Path.Combine(root, $"{folderVersion}-{ex["name"]!.Value<string>()}.ortr");
                        WriteRawPackage(legacyPath, legacyCbor);
                        byte[] originalBytes = File.ReadAllBytes(legacyPath);

                        var exErr = Assert.Throws<InvalidDataException>(() => OrtrPackage.Read(legacyPath));
                        Assert.That(exErr!.Message, Does.StartWith("ERR_ORTR_VERSION_UNSUPPORTED"));
                        Assert.That(File.ReadAllBytes(legacyPath), Is.EqualTo(originalBytes));
                    }
                    continue;
                }

                sawCurrent = true;
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    OrtrLaneLayout? mapLayout = null;
                    if (ex["mapLayout"] is JObject ml)
                    {
                        mapLayout = new OrtrLaneLayout(
                            ml["keyCount"]!.Value<int>(),
                            ml["scratchMask"]!.Value<ulong>(),
                            ml["twoHalves"]!.Value<bool>());
                    }

                    var replay = new OrtrReplay
                    {
                        Version = version,
                        Origin = OrtrReplay.OriginOpenRt,
                        ChartHash = chartHash,
                        GameVersion = "0.9.0",
                        Ruleset = ex["ruleset"]!.Value<ulong>(),
                        RulesVersion = ex["rulesVersion"]!.Value<string>()!,
                        RhythmJudgeLevel = ex["rhythmJudgeLevel"]?.Type == JTokenType.Integer ? ex["rhythmJudgeLevel"]!.Value<int>() : null,
                        RatePermille = ex["ratePermille"]!.Value<ulong>(),
                        AudioOffsetMs = ex["audioOffsetMs"]!.Value<long>(),
                        VisualOffsetMs = ex["visualOffsetMs"]!.Value<long>(),
                        ReleaseOffsetMs = ex["releaseOffsetMs"]!.Value<long>(),
                        WindowsTicks = ex["windowsTicks"]!.Values<long>().ToArray(),
                        ReleaseWindowsTicks = ex["releaseWindowsTicks"]!.Values<long>().ToArray(),
                        FirstTicks = ex["firstTicks"]!.Value<long>(),
                        SourceFileSha256 = NullIfEmpty(ex["sourceFileSha256"]!.Value<string>()),
                        ReadingVersion = NullIfEmpty(ex["readingVersion"]!.Value<string>()),
                        SourceChart = NullIfEmpty(ex["sourceChart"]!.Value<string>()),
                        BmsMd5 = NullIfEmpty(ex["bmsMd5"]!.Value<string>()),
                        ProfileId = NullIfEmpty(ex["profileId"]!.Value<string>()),
                        KeyCount = ex["keyCount"]?.Type == JTokenType.Integer ? ex["keyCount"]!.Value<int>() : null,
                        ScratchMask = ex["scratchMask"]?.Type == JTokenType.Integer ? ex["scratchMask"]!.Value<ulong>() : null,
                        Halves = ex["halves"]?.Type == JTokenType.Integer ? ex["halves"]!.Value<int>() : null,
                        MapLayout = mapLayout,
                        Events = new List<OrtrEvent>
                        {
                            new(10_000_000, 0, OrtrEventKind.Press),
                            new(10_500_000, 0, OrtrEventKind.Release)
                        }
                    };

                    string path = Path.Combine(root, ex["name"]!.Value<string>() + ".ortr");
                    OrtrPackage.Write(path, replay);
                    byte[] cbor1 = OrtrPackage.EncodeReplayCbor(replay);

                    var read = OrtrPackage.Read(path);
                    byte[] cbor2 = OrtrPackage.EncodeReplayCbor(read.Replay);

                    Assert.That(cbor2, Is.EqualTo(cbor1), ex["name"]!.Value<string>());
                    Assert.That(read.Replay.Version, Is.EqualTo(version));
                    Assert.That(read.Replay.SourceFileSha256, Is.EqualTo(replay.SourceFileSha256));
                    Assert.That(read.Replay.ReadingVersion, Is.EqualTo(replay.ReadingVersion));
                    Assert.That(read.Replay.SourceChart, Is.EqualTo(replay.SourceChart));
                    Assert.That(read.Replay.BmsMd5, Is.EqualTo(replay.BmsMd5));
                    Assert.That(read.Replay.ProfileId, Is.EqualTo(replay.ProfileId));
                    Assert.That(read.Replay.MapLayout, Is.EqualTo(replay.MapLayout));
                    Assert.That(read.Replay.WindowsTicks, Is.EqualTo(replay.WindowsTicks));
                    Assert.That(read.Replay.ReleaseWindowsTicks, Is.EqualTo(replay.ReleaseWindowsTicks));
                    Assert.That(read.Replay.FirstTicks, Is.EqualTo(replay.FirstTicks));
                }
            }

            Assert.That(sawCurrent, Is.True);
        }

        [TestCase(1, 0)]
        [TestCase(1, 1)]
        [TestCase(2, 0)]
        [TestCase(2, 1)]
        public void NumberedReplayVersionsAreRefusedWithoutTouchingFile(int major, int minor)
        {
            byte[] cbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0);
                w.WriteStartArray(2);
                w.WriteUInt64((ulong)major);
                w.WriteUInt64((ulong)minor);
                w.WriteEndArray();
                w.WriteUInt64(1);
                w.WriteUInt64(0);
                w.WriteEndMap();
            });
            string path = Path.Combine(root, $"legacy-{major}-{minor}.ortr");
            WriteRawPackage(path, cbor);
            byte[] originalBytes = File.ReadAllBytes(path);

            var ex = Assert.Throws<InvalidDataException>(() => OrtrPackage.Read(path));
            Assert.That(ex!.Message, Does.StartWith("ERR_ORTR_VERSION_UNSUPPORTED"));
            Assert.That(File.Exists(path), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(originalBytes));
        }

        [Test]
        public void UnknownDatedReplayVersionIsRefusedWithoutTouchingFile()
        {
            byte[] cbor = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0);
                w.WriteTextString("2099-01-01");
                w.WriteUInt64(1);
                w.WriteUInt64(0);
                w.WriteEndMap();
            });
            string path = Path.Combine(root, "future.ortr");
            WriteRawPackage(path, cbor);
            byte[] originalBytes = File.ReadAllBytes(path);

            var ex = Assert.Throws<InvalidDataException>(() => OrtrPackage.Read(path));
            Assert.That(ex!.Message, Does.StartWith("ERR_ORTR_VERSION_UNSUPPORTED"));
            Assert.That(File.Exists(path), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(originalBytes));
        }

        private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

        private static void WriteRawPackage(string path, byte[] replayCbor)
        {
            using var archive = PackageArchive.Create();
            archive.SetEntry(OrtrPackage.ReplayEntryName, replayCbor, System.IO.Compression.CompressionLevel.Optimal);
            archive.SetText(OrtrPackage.HashEntryName, OrtrPackage.ComputeReplaySha256(replayCbor), System.IO.Compression.CompressionLevel.NoCompression);
            archive.Save(path);
        }
    }
}
