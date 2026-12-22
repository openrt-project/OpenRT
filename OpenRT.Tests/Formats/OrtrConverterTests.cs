using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtrConverterTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortr-conv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void ImportUnwrapsReplayAndReplayDataWrappersAndSetsOrigin1Ruleset1Metadata()
        {
            const string innerJson = """
            {
              "mapsetId": "ms-101",
              "difficultyId": "diff-5",
              "difficultyName": "Insane",
              "mods": ["DT", "NF", "UNKNOWN_MOD", "PF"],
              "judgments": { "perfect": 12, "good": 3, "ok": 1, "miss": 0, "caught": 4, "catchMiss": 2 },
              "accuracy": 98.42,
              "isFailed": false,
              "clientVersion": "1.9.3",
              "metadata": {
                "rating": 5.75,
                "device": "mechanical",
                "nested": { "gain": 0.25, "flags": [true, null, 7] }
              },
              "inputs": [
                { "timestamp": 100, "preciseTimestamp": 0.1, "type": "keydown", "key": "d", "actualChar": "d" },
                { "timestamp": 150, "type": "keyup", "key": "D", "actualChar": "D" }
              ]
            }
            """;

            var direct = OrtrConverter.ImportRtr(innerJson);
            var wrappedReplay = OrtrConverter.ImportRtr("{\"replay\":" + innerJson + "}");
            var wrappedReplayData = OrtrConverter.ImportRtr("{\"replayData\":" + innerJson + "}");

            foreach (var r in new[] { direct, wrappedReplay, wrappedReplayData })
            {
                Assert.That(r.Origin, Is.EqualTo(OrtrReplay.OriginRhythmTyper));
                Assert.That(r.Ruleset, Is.EqualTo(OrtrReplay.RulesetRhythmTyper));
                Assert.That(r.RulesVersion, Is.EqualTo(1UL));
                Assert.That(r.MapId, Is.EqualTo("ms-101"));
                Assert.That(r.ChartId, Is.EqualTo("diff-5"));
                Assert.That(r.ChartName, Is.EqualTo("Insane"));
                Assert.That(r.Mods, Is.EqualTo(new[] { "double-time", "no-fail", "perfect" }));
                Assert.That(r.RatePermille, Is.EqualTo(1500UL));
                Assert.That(r.AudioOffsetMs, Is.EqualTo(0L));
                Assert.That(r.VisualOffsetMs, Is.EqualTo(0L));
                Assert.That(r.ReleaseOffsetMs, Is.EqualTo(0L));
                Assert.That(r.WindowsTicks, Is.Null);
                Assert.That(r.Results, Is.Null);
                Assert.That(r.StoryboardVisuals, Is.Null);
                Assert.That(r.Events, Is.EqualTo(new[]
                {
                    new OrtrEvent(1_000_000, 12, OrtrEventKind.Press),
                    new OrtrEvent(1_500_000, 12, OrtrEventKind.Release)
                }));
                Assert.That(r.Import!.Judgments, Is.EqualTo(new ulong[] { 12, 3, 1, 0, 4, 2 }));
                Assert.That(r.Import.Accuracy, Is.EqualTo("98.42"));
                Assert.That(r.Import.IsFailed, Is.False);
                Assert.That(r.Import.ClientVersion, Is.EqualTo("1.9.3"));
                Assert.That(r.Import.AttemptsDropped, Is.EqualTo(0UL));
                Assert.That(r.Import.Metadata!.TryGetProperty("rating", out var rating), Is.True);
                Assert.That(rating.Kind, Is.EqualTo(OrtrCborValueKind.Float));
                Assert.That(rating.FloatValue, Is.EqualTo(5.75));
            }
        }

        [Test]
        public void ImportDropsEarlierAttemptsOnBackwardJumpOver200MsAndPreservesSmallJitter()
        {
            const string json = """
            {
              "mods": ["HT"],
              "inputs": [
                { "timestamp": 500, "type": "keydown", "key": "a", "actualChar": "a" },
                { "timestamp": 1200, "type": "keyup", "key": "a", "actualChar": "a" },
                { "timestamp": 999, "type": "keydown", "key": "s", "actualChar": "s" },
                { "timestamp": 1500, "type": "keyup", "key": "s", "actualChar": "s" },
                { "timestamp": 200, "type": "keydown", "key": "d", "actualChar": "d" },
                { "timestamp": 400, "type": "keyup", "key": "d", "actualChar": "d" },
                { "timestamp": 200, "type": "keydown", "key": "f", "actualChar": "f" },
                { "timestamp": 450, "type": "keyup", "key": "f", "actualChar": "f" }
              ]
            }
            """;

            // 1200 -> 999 (jump 201ms > 200ms) drops attempt 1; 1500 -> 200 drops attempt 2; 400 -> 200 (exact 200ms) stays in attempt 3.
            var replay = OrtrConverter.ImportRtr(json);
            Assert.That(replay.RatePermille, Is.EqualTo(750UL));
            Assert.That(replay.Import!.AttemptsDropped, Is.EqualTo(2UL));
            Assert.That(replay.Events, Is.EqualTo(new[]
            {
                new OrtrEvent(2_000_000, FormatKeys.FromRhythmTyper("d"), OrtrEventKind.Press),
                new OrtrEvent(4_000_000, FormatKeys.FromRhythmTyper("d"), OrtrEventKind.Release),
                new OrtrEvent(4_000_000, FormatKeys.FromRhythmTyper("f"), OrtrEventKind.Press),
                new OrtrEvent(4_500_000, FormatKeys.FromRhythmTyper("f"), OrtrEventKind.Release)
            }));
        }

        [Test]
        public void ImportMapsAll41KeysIncludingNumberRowAndSpaceAndPreservesOffLayoutAndFreeTypeInputs()
        {
            var inputsJson = new List<string>();
            int ts = 100;
            // All 41 keys: 0..29 (qwertyuiop / asdfghjkl; / zxcvbnm,./), 30..39 (1234567890), 40 (" " and "space").
            const string rowKeys = "qwertyuiopasdfghjkl;zxcvbnm,./1234567890";
            for (int i = 0; i < rowKeys.Length; i++)
            {
                string keyStr = (i % 2 == 0 ? char.ToUpperInvariant(rowKeys[i]) : rowKeys[i]).ToString();
                inputsJson.Add($"{{\"timestamp\":{ts},\"type\":\"keydown\",\"key\":{JsonSerializer.Serialize(keyStr)},\"actualChar\":{JsonSerializer.Serialize(keyStr)}}}");
                ts += 10;
            }
            // Insert freeType at position 40, " " (key 40) at 41, off-layout Shift at 42, "space" (key 40) at 43, off-layout "[" at 44.
            inputsJson.Add($"{{\"timestamp\":{ts},\"type\":\"freeType\",\"key\":\"a\",\"actualChar\":\"a\"}}");
            ts += 10;
            inputsJson.Add($"{{\"timestamp\":{ts},\"type\":\"keydown\",\"key\":\" \",\"actualChar\":\" \"}}");
            ts += 10;
            inputsJson.Add($"{{\"timestamp\":{ts},\"type\":\"keydown\",\"key\":\"Shift\"}}");
            ts += 10;
            inputsJson.Add($"{{\"timestamp\":{ts},\"type\":\"keyup\",\"key\":\"SPACE\",\"actualChar\":\" \"}}");
            ts += 10;
            inputsJson.Add($"{{\"timestamp\":{ts},\"type\":\"keydown\",\"key\":\"[\",\"actualChar\":\"[\"}}");

            string json = "{\"mods\":[\"NC\",\"DC\",\"SD\",\"AT\"],\"inputs\":[" + string.Join(",", inputsJson) + "]}";
            var replay = OrtrConverter.ImportRtr(json);

            Assert.That(replay.Mods, Is.EqualTo(new[] { "nightcore", "daycore", "sudden-death", "autoplay" }));
            Assert.That(replay.RatePermille, Is.EqualTo(1500UL));
            Assert.That(replay.Events, Has.Count.EqualTo(42));
            for (byte k = 0; k < 40; k++)
                Assert.That(replay.Events[k].Key, Is.EqualTo(k));
            Assert.That(replay.Events[40].Key, Is.EqualTo(FormatKeys.SpaceKey));
            Assert.That(replay.Events[40].Kind, Is.EqualTo(OrtrEventKind.Press));
            Assert.That(replay.Events[41].Key, Is.EqualTo(FormatKeys.SpaceKey));
            Assert.That(replay.Events[41].Kind, Is.EqualTo(OrtrEventKind.Release));

            Assert.That(replay.Import!.OtherInputs, Is.EqualTo(new[]
            {
                new OrtrOtherInput(40, 500, "freeType", "a", "a"),
                new OrtrOtherInput(42, 520, "keydown", "Shift", null),
                new OrtrOtherInput(44, 540, "keydown", "[", "[")
            }));
        }

        [Test]
        public void ExportUsesHalfAwayFromZeroRoundingAndStableSortWhenOffsetsReorderEvents()
        {
            // pressOffset = 10 * 1000 * 10 = 100_000; releaseOffsetTotal = (10 + 15) * 1000 * 10 = 250_000.
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                MapId = "ms-77",
                ChartId = "ch-3",
                ChartName = "Normal",
                Player = "Sora",
                PlayedAtUnixSeconds = 1792434600,
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = 1,
                Mods = new List<string> { "double-time", "no-fail" },
                RatePermille = 1000,
                AudioOffsetMs = 10,
                VisualOffsetMs = 5,
                ReleaseOffsetMs = 15,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Results = new OrtrResults { Counts = new ulong[] { 1, 0, 0, 0, 0, 0 }, Score = 320, Accuracy = 10_000_000, MaxCombo = 1 },
                Events = new List<OrtrEvent>
                {
                    // Press at 95_000 -> d = -5_000 -> -1 ms (half away from zero).
                    new(95_000, FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Press),
                    // Press at 95_001 -> d = -4_999 -> 0 ms.
                    new(95_001, FormatKeys.FromRhythmTyper("s"), OrtrEventKind.Press),
                    // Press at 104_999 -> d = +4_999 -> 0 ms (ties with S at 0 ms, stays after S).
                    new(104_999, FormatKeys.FromRhythmTyper("d"), OrtrEventKind.Press),
                    // Press at 105_000 -> d = +5_000 -> +1 ms (half away from zero).
                    new(105_000, FormatKeys.FromRhythmTyper("f"), OrtrEventKind.Press),
                    // Press at 300_000 -> d = +200_000 -> +20 ms.
                    new(300_000, FormatKeys.FromRhythmTyper("j"), OrtrEventKind.Press),
                    // Release at 350_000 -> d = 350_000 - 250_000 = +100_000 -> +10 ms (sorts BEFORE J at +20 ms).
                    new(350_000, FormatKeys.SpaceKey, OrtrEventKind.Release)
                }
            };

            string exported = OrtrConverter.ExportRtr(replay);
            using var doc = JsonDocument.Parse(exported);
            var rootEl = doc.RootElement;

            Assert.That(rootEl.GetProperty("mapsetId").GetString(), Is.EqualTo("ms-77"));
            Assert.That(rootEl.GetProperty("difficultyId").GetString(), Is.EqualTo("ch-3"));
            Assert.That(rootEl.GetProperty("difficultyName").GetString(), Is.EqualTo("Normal"));
            Assert.That(rootEl.GetProperty("mods").EnumerateArray().Select(e => e.GetString()).ToArray(), Is.EqualTo(new[] { "DT", "NF" }));

            // Ruleset 0 export must omit judgments, accuracy, playedAt, player, windows, offsets, and preciseTimestamp.
            Assert.That(rootEl.TryGetProperty("judgments", out _), Is.False);
            Assert.That(rootEl.TryGetProperty("accuracy", out _), Is.False);
            Assert.That(rootEl.TryGetProperty("playedAt", out _), Is.False);
            Assert.That(rootEl.TryGetProperty("player", out _), Is.False);
            Assert.That(rootEl.TryGetProperty("windows", out _), Is.False);

            var inputs = rootEl.GetProperty("inputs").EnumerateArray()
                .Select(i => (
                    Ts: i.GetProperty("timestamp").GetInt64(),
                    Type: i.GetProperty("type").GetString()!,
                    Key: i.GetProperty("key").GetString()!,
                    Actual: i.GetProperty("actualChar").GetString()!,
                    HasPrecise: i.TryGetProperty("preciseTimestamp", out _)))
                .ToArray();

            Assert.That(inputs.All(i => !i.HasPrecise && i.Key == i.Actual), Is.True);
            Assert.That(inputs.Select(i => (i.Ts, i.Type, i.Key)).ToArray(), Is.EqualTo(new[]
            {
                (-1L, "keydown", "a"),
                (0L, "keydown", "s"),
                (0L, "keydown", "d"),
                (1L, "keydown", "f"),
                (10L, "keyup", " "),
                (20L, "keydown", "j")
            }));
        }

        [Test]
        public void Origin1RoundTripThroughOrtrPackageInterleavesOtherInputsAtExactPositionsAndRestoresJudgmentsAndMetadata()
        {
            const string sourceRtr = """
            {
              "mapsetId": "ms-500",
              "difficultyId": "diff-9",
              "difficultyName": "Master",
              "mods": ["DT", "SD"],
              "judgments": { "perfect": 40, "good": 5, "ok": 1, "miss": 2, "caught": 6, "catchMiss": 1 },
              "accuracy": 95.625,
              "isFailed": true,
              "clientVersion": "3.1.0",
              "metadata": { "comboPeak": 28, "latency": 12.5, "tags": ["test", 3.5] },
              "inputs": [
                { "timestamp": 100, "type": "freeType", "key": "h", "actualChar": "h" },
                { "timestamp": 120, "type": "keydown", "key": "d", "actualChar": "d" },
                { "timestamp": 140, "type": "keydown", "key": "Shift" },
                { "timestamp": 160, "type": "keyup", "key": "d", "actualChar": "d" },
                { "timestamp": 180, "type": "keydown", "key": "Escape", "actualChar": null }
              ]
            }
            """;

            string inPath = Path.Combine(root, "in.rtr");
            string ortrPath = Path.Combine(root, "mid.ortr");
            string outPath = Path.Combine(root, "out.rtr");
            File.WriteAllText(inPath, sourceRtr);

            var imported = OrtrConverter.ImportRtrFile(inPath);
            OrtrPackage.Write(ortrPath, imported);
            var reloaded = OrtrPackage.Read(ortrPath).Replay;
            OrtrConverter.ExportRtrFile(reloaded, outPath);

            using var doc = JsonDocument.Parse(File.ReadAllText(outPath));
            var rootEl = doc.RootElement;
            Assert.That(rootEl.GetProperty("mods").EnumerateArray().Select(e => e.GetString()).ToArray(), Is.EqualTo(new[] { "DT", "SD" }));
            Assert.That(rootEl.GetProperty("accuracy").GetDouble(), Is.EqualTo(95.625));
            Assert.That(rootEl.GetProperty("isFailed").GetBoolean(), Is.True);
            Assert.That(rootEl.GetProperty("clientVersion").GetString(), Is.EqualTo("3.1.0"));

            var j = rootEl.GetProperty("judgments");
            Assert.That(new[]
            {
                j.GetProperty("perfect").GetUInt64(),
                j.GetProperty("good").GetUInt64(),
                j.GetProperty("ok").GetUInt64(),
                j.GetProperty("miss").GetUInt64(),
                j.GetProperty("caught").GetUInt64(),
                j.GetProperty("catchMiss").GetUInt64()
            }, Is.EqualTo(new ulong[] { 40, 5, 1, 2, 6, 1 }));

            var meta = rootEl.GetProperty("metadata");
            Assert.That(meta.GetProperty("comboPeak").GetInt64(), Is.EqualTo(28));
            Assert.That(meta.GetProperty("latency").GetDouble(), Is.EqualTo(12.5));

            var inputs = rootEl.GetProperty("inputs").EnumerateArray().ToArray();
            Assert.That(inputs.Select(i => (
                i.GetProperty("timestamp").GetInt64(),
                i.GetProperty("type").GetString(),
                i.GetProperty("key").GetString(),
                i.TryGetProperty("actualChar", out var ac) ? ac.GetString() : null)).ToArray(),
                Is.EqualTo(new (long, string?, string?, string?)[]
                {
                    (100, "freeType", "h", "h"),
                    (120, "keydown", "d", "d"),
                    (140, "keydown", "Shift", null),
                    (160, "keyup", "d", "d"),
                    (180, "keydown", "Escape", null)
                }));
        }

        [Test]
        public void ExportRefusesNonRhythmTyperModsAndListsAllUnmappableMods()
        {
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = 1,
                Mods = new List<string> { "double-time", "od-override", "custom-mirror" },
                RatePermille = 1500,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 }
            };

            var ex = Assert.Throws<InvalidDataException>(() => OrtrConverter.ExportRtr(replay));
            Assert.That(ex!.Message, Does.Contain("ERR_ORTR_EXPORT_UNMAPPABLE_MODS"));
            Assert.That(ex.Message, Does.Contain("od-override"));
            Assert.That(ex.Message, Does.Contain("custom-mirror"));
            Assert.That(ex.Message, Does.Not.Contain("double-time"));
        }
    }
}
