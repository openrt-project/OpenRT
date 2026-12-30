using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Formats
{
    /// <summary>Rhythm Judge replays (rulesets 4 and 5): what is written, what is refused, and what is shown of them.</summary>
    [TestFixture]
    public class RhythmJudgeReplayTests
    {
        private static readonly byte[] ChartHash = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();

        private static OrtrReplay RhythmJudgeReplay(ulong ruleset, int level = 7, int ratePermille = 1000)
        {
            TickJudgeWindows press = RhythmJudgeRules.PressWindows(level, ratePermille);
            TickJudgeWindows release = RhythmJudgeRules.ReleaseWindows(level, ratePermille);
            return new OrtrReplay
            {
                ChartHash = ChartHash.ToArray(),
                GameVersion = "0.1.0",
                Ruleset = ruleset,
                RulesVersion = OrtrPackage.CurrentRulesVersionFor(ruleset)!,
                RatePermille = (ulong)ratePermille,
                KeyCount = ruleset == OrtrReplay.RulesetRhythmJudgeLanes ? 4 : null,
                WindowsTicks = new[] { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad, press.Miss },
                ReleaseWindowsTicks = new[] { release.Marvelous, release.Perfect, release.Great, release.Good, release.Bad, release.Miss },
                RhythmJudgeLevel = level,
                Events = new List<OrtrEvent>
                {
                    new(10_000_000, 1, OrtrEventKind.Press),
                    new(12_000_000, 1, OrtrEventKind.Release)
                },
                Results = new OrtrResults { Counts = new ulong[] { 0, 0, 0, 0, 2, 0 }, Score = 102, Accuracy = 0, MaxCombo = 2 }
            };
        }

        private static Dictionary<ulong, byte[]> TopMap(byte[] cbor)
        {
            var reader = DeterministicCbor.CreateReader(cbor, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader);
            var map = new Dictionary<ulong, byte[]>(count);
            for (int i = 0; i < count; i++)
            {
                ulong key = reader.ReadUInt64();
                map[key] = reader.ReadEncodedValue().ToArray();
            }
            reader.ReadEndMap();
            return map;
        }

        private static byte[] Value(Action<CborWriter> write) => DeterministicCbor.Encode(write);

        private static byte[] Array(params ulong[] values) => Value(w =>
        {
            w.WriteStartArray(values.Length);
            foreach (ulong value in values) w.WriteUInt64(value);
            w.WriteEndArray();
        });

        // A valid replay with some of its top-level values replaced, or left out where the value is null.
        private static byte[] Package(OrtrReplay replay, params (ulong Key, byte[]? Value)[] changes)
        {
            var map = TopMap(OrtrPackage.EncodeReplayCbor(replay));
            foreach (var (key, value) in changes)
            {
                if (value == null) map.Remove(key);
                else map[key] = value;
            }
            byte[] cbor = DeterministicCbor.Encode(w => DeterministicCbor.WriteSortedUIntMap(
                w, map.Select(kv => (kv.Key, (Action<CborWriter>)(cw => cw.WriteEncodedValue(kv.Value))))));

            using var stream = new MemoryStream();
            using (var archive = PackageArchive.Create())
            {
                archive.SetEntry(OrtrPackage.ReplayEntryName, cbor, CompressionLevel.Optimal);
                archive.SetEntry(OrtrPackage.HashEntryName, Encoding.ASCII.GetBytes(OrtrPackage.ComputeReplaySha256(cbor)), CompressionLevel.NoCompression);
                archive.Save(stream);
            }
            return stream.ToArray();
        }

        private static OrtrReplay Read(byte[] package)
        {
            using var stream = new MemoryStream(package);
            return OrtrPackage.Read(stream).Replay;
        }

        [TestCase(OrtrReplay.RulesetRhythmJudgeTyping)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void ARhythmJudgeReplayIsWrittenWithItsDatedVersionAndReadBackAsItWas(ulong ruleset)
        {
            foreach (int level in new[] { 1, 7, 13 })
            {
                OrtrReplay replay = RhythmJudgeReplay(ruleset, level, ratePermille: 1500);
                byte[] cbor = OrtrPackage.EncodeReplayCbor(replay);
                var map = TopMap(cbor);
                Assert.That(map[0], Is.EqualTo(Value(w => w.WriteTextString(OrtrPackage.Version))));
                Assert.That(map.Keys, Is.SupersetOf(new ulong[] { 16, 25, 26 }));

                OrtrReplay read = Read(Package(replay));
                Assert.That(read.Version, Is.EqualTo(OrtrPackage.Version));
                Assert.That(read.Ruleset, Is.EqualTo(ruleset));
                Assert.That(read.RhythmJudgeLevel, Is.EqualTo(level));
                Assert.That(read.WindowsTicks, Is.EqualTo(replay.WindowsTicks));
                Assert.That(read.ReleaseWindowsTicks, Is.EqualTo(replay.ReleaseWindowsTicks));
                Assert.That(read.KeyCount, Is.EqualTo(replay.KeyCount));
                Assert.That(read.UnknownTopKeys, Is.Empty);
                Assert.That(OrtrPackage.EncodeReplayCbor(read), Is.EqualTo(cbor));
            }
        }

        [TestCase(OrtrReplay.RulesetRhythmJudgeTyping)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void ReadingRefusesMissingWrongAndImpossibleValues(ulong ruleset)
        {
            OrtrReplay replay = RhythmJudgeReplay(ruleset);
            ulong major = ruleset == OrtrReplay.RulesetRhythmJudgeLanes ? 2UL : 1UL;
            ulong[] press = replay.WindowsTicks!.Select(t => (ulong)t).ToArray();
            ulong[] release = replay.ReleaseWindowsTicks!.Select(t => (ulong)t).ToArray();
            ulong[] other = RhythmJudgeReplay(ruleset, level: 8).WindowsTicks!.Select(t => (ulong)t).ToArray();

            var cases = new List<(string Name, (ulong, byte[]?)[] Changes)>
            {
                ("no press windows", new (ulong, byte[]?)[] { (16, null) }),
                ("no release windows", new (ulong, byte[]?)[] { (25, null) }),
                ("no level", new (ulong, byte[]?)[] { (26, null) }),
                ("level 0", new (ulong, byte[]?)[] { (26, Value(w => w.WriteUInt64(0))) }),
                ("level 14", new (ulong, byte[]?)[] { (26, Value(w => w.WriteUInt64(14))) }),
                ("a level past 32 bits", new (ulong, byte[]?)[] { (26, Value(w => w.WriteUInt64(1UL << 40))) }),
                ("a level that is text", new (ulong, byte[]?)[] { (26, Value(w => w.WriteTextString("7"))) }),
                ("another level's windows", new (ulong, byte[]?)[] { (16, Array(other)) }),
                ("another level", new (ulong, byte[]?)[] { (26, Value(w => w.WriteUInt64(8))) }),
                ("release windows like the press windows", new (ulong, byte[]?)[] { (25, Array(press)) }),
                ("five release windows", new (ulong, byte[]?)[] { (25, Array(release.Take(5).ToArray())) }),
                ("release windows that shrink", new (ulong, byte[]?)[] { (25, Array(release.Reverse().ToArray())) }),
                ("a speed the windows were not made for", new (ulong, byte[]?)[] { (12, Value(w => w.WriteUInt64(1001))) }),
                ("a speed past 32 bits", new (ulong, byte[]?)[] { (12, Value(w => w.WriteUInt64(1UL << 33))) }),
                ("numbered version", new (ulong, byte[]?)[] { (0, Array(major, 1)) }),
                ("unknown dated version", new (ulong, byte[]?)[] { (0, Value(w => w.WriteTextString("2099-01-01"))) })
            };
            if (ruleset == OrtrReplay.RulesetRhythmJudgeLanes)
            {
                cases.Add(("no key count", new (ulong, byte[]?)[] { (23, null) }));
            }
            else
            {
                cases.Add(("a key count on a Typing replay", new (ulong, byte[]?)[] { (23, Value(w => w.WriteUInt64(4))) }));
            }

            Assert.Multiple(() =>
            {
                foreach (var (name, changes) in cases)
                {
                    var refused = Assert.Throws<InvalidDataException>(() => Read(Package(replay, changes)), name);
                    Assert.That(refused?.Message, Does.StartWith("ERR_ORTR_"), name);
                }
            });
        }

        [Test]
        public void ARulesVersionThisReaderDoesNotKnowOpensWithWhateverItHolds()
        {
            byte[] package = Package(RhythmJudgeReplay(OrtrReplay.RulesetRhythmJudgeTyping),
                (10, Value(w => w.WriteTextString("2099-01-01"))),
                (26, Value(w => w.WriteUInt64(20))),
                (16, Array(1, 2, 3, 4, 5, 6)));

            OrtrReplay read = Read(package);
            Assert.That(read.RulesVersion, Is.EqualTo("2099-01-01"));
            Assert.That(read.RhythmJudgeLevel, Is.EqualTo(20));
            Assert.That(read.Results!.Score, Is.EqualTo(102UL));
            Assert.That(() => OrtrPackage.Rejudge(read, new OrtmChart()), Throws.TypeOf<NotSupportedException>());
        }

        [Test]
        public void WritingRefusesWhatReadingRefuses()
        {
            void Refused(Action<OrtrReplay> change, ulong ruleset = OrtrReplay.RulesetRhythmJudgeTyping)
            {
                OrtrReplay replay = RhythmJudgeReplay(ruleset);
                change(replay);
                var refused = Assert.Throws<InvalidDataException>(() => OrtrPackage.EncodeReplayCbor(replay));
                Assert.That(refused!.Message, Does.StartWith("ERR_ORTR_FIELD_INVALID"));
            }

            Refused(r => r.WindowsTicks = null);
            Refused(r => r.ReleaseWindowsTicks = null);
            Refused(r => r.RhythmJudgeLevel = null);
            Refused(r => r.RhythmJudgeLevel = 14);
            Refused(r => r.RhythmJudgeLevel = 8);
            Refused(r => r.RatePermille = 1001);
            Refused(r => r.ReleaseWindowsTicks = r.WindowsTicks);
            Refused(r => r.KeyCount = 4);
            Refused(r => r.KeyCount = null, OrtrReplay.RulesetRhythmJudgeLanes);

            // A level belongs to Rhythm Judge alone, and release windows are required for every ruleset.
            Refused(r => r.Ruleset = OrtrReplay.RulesetOpenRt);
            Refused(r => { r.Ruleset = OrtrReplay.RulesetOpenRt; r.ReleaseWindowsTicks = null; r.RhythmJudgeLevel = null; });
        }

        [Test]
        public void ALanePlayStoresItsMineHitsAndNoMoreThanItHasPresses()
        {
            OrtrReplay replay = RhythmJudgeReplay(OrtrReplay.RulesetRhythmJudgeLanes);
            replay.Results!.MineHits = 1;

            OrtrReplay read = Read(Package(replay));
            Assert.That(read.Results!.MineHits, Is.EqualTo(1UL));
            Assert.That(read.Results.UnknownKeys, Is.Empty);
            Assert.That(OrtrPackage.EncodeReplayCbor(read), Is.EqualTo(OrtrPackage.EncodeReplayCbor(replay)));

            // The replay holds one press.
            replay.Results.MineHits = 2;
            var written = Assert.Throws<InvalidDataException>(() => OrtrPackage.EncodeReplayCbor(replay));
            Assert.That(written!.Message, Does.StartWith("ERR_ORTR_RESULTS_INVALID"));

            replay.Results.MineHits = null;
            replay.Results.UnknownKeys[4] = Value(w => w.WriteUInt64(2));
            var refused = Assert.Throws<InvalidDataException>(() => Read(Package(replay)));
            Assert.That(refused!.Message, Does.StartWith("ERR_ORTR_RESULTS_INVALID"));

            replay.Results.UnknownKeys[4] = Value(w => w.WriteTextString("1"));
            Assert.That(() => Read(Package(replay)), Throws.TypeOf<InvalidDataException>().With.Message.StartsWith("ERR_ORTR_RESULTS_INVALID"));

            // Under another ruleset the key means nothing, and is kept as it is.
            OrtrReplay typing = RhythmJudgeReplay(OrtrReplay.RulesetRhythmJudgeTyping);
            typing.Results!.UnknownKeys[4] = Value(w => w.WriteUInt64(9));
            OrtrReplay kept = Read(Package(typing));
            Assert.That(kept.Results!.MineHits, Is.Null);
            Assert.That(kept.Results.UnknownKeys.Keys, Is.EqualTo(new ulong[] { 4 }));

            typing.Results.UnknownKeys.Clear();
            typing.Results.MineHits = 1;
            var misplaced = Assert.Throws<InvalidDataException>(() => OrtrPackage.EncodeReplayCbor(typing));
            Assert.That(misplaced!.Message, Does.StartWith("ERR_ORTR_RESULTS_INVALID"));
        }

        [Test]
        public void ARhythmJudgeTypingReplayIsJudgedAgainByItsLevelAndCanBePlayedBack()
        {
            OrtrReplay replay = RhythmJudgeReplay(OrtrReplay.RulesetRhythmJudgeTyping);
            var chart = new OrtmChart { Notes = { new OrtmNote(10_000_000, 1) } };

            TickJudgeSummary summary = OrtrPackage.Rejudge(replay, chart).Summary;

            Assert.That((summary.Marvelous, summary.AccuracyE5), Is.EqualTo((1L, RhythmJudgeRules.FullPoints)));
            Assert.That(new ReplayPlayer(replay).Windows, Is.EqualTo(RhythmJudgeRules.PressWindows(7, 1000)));
        }

        [Test]
        public void ARhythmJudgeTypingReplayIsAcceptedForWatching()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-watch-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "Replays"));
                OrtrPackage.Write(Path.Combine(root, "Replays", "rhythm-judge.ortr"), RhythmJudgeReplay(OrtrReplay.RulesetRhythmJudgeTyping));
                var result = Game.TryLoadReplayForPlayback(root, "Replays/rhythm-judge.ortr", expectedChartHash: null);

                Assert.That(result.Succeeded, Is.True, result.UserMessage);
                Assert.That(result.Player!.Replay.RhythmJudgeLevel, Is.EqualTo(7));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestCase(OrtrReplay.RulesetRhythmJudgeTyping, GameMode.Typing)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes, GameMode.Vsrg)]
        public void TheLibraryShowsTheStoredResultsAndNamesNoOtherRules(ulong ruleset, GameMode mode)
        {
            // R1 has a 180 ms Bad window like the J levels, and the OD mod means nothing to Rhythm Judge.
            OrtrReplay replay = RhythmJudgeReplay(ruleset, level: 1);
            replay.Mods.Add("od-override=8");

            PlayRecord record = PlayEvaluator.Evaluate(replay, "Replays/rhythm-judge.ortr", new string('0', 64), 0, 0);

            Assert.That(record.Mode, Is.EqualTo(mode));
            Assert.That(record.Ruleset, Is.EqualTo((int)ruleset));
            Assert.That(record.Score, Is.EqualTo(102L));
            Assert.That(record.AccuracyE5, Is.Zero, "a stored accuracy of 0 is not estimated from the counts");
            Assert.That(record.Accuracy, Is.Zero);
            Assert.That(record.Bad, Is.EqualTo(2));
            Assert.That(record.JudgeLevel, Is.Null);
            Assert.That(record.OdOverride, Is.Null);
            Assert.That(record.R7Grade, Is.Empty);

            var now = DateTimeOffset.UtcNow;
            Assert.That(Game.ProjectScoreRow(record, isR7: true, now).JudgeLabel, Is.EqualTo("R1"));
            PlayResult past = Game.BuildPastPlayResult(record, preferR7: true, canExport: true, now);
            Assert.That(past.RatingLabel, Is.EqualTo(RatingWords.Heading(false)));
            Assert.That(past.JudgeLabel, Is.EqualTo("R1"));
            // Past lane plays offer no watching under any rules.
            Assert.That(past.CanWatchReplay, Is.EqualTo(mode == GameMode.Typing));
            Assert.That(past.Accuracy, Is.Zero);
        }

        [TestCase(OrtrReplay.RulesetRhythmJudgeTyping)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void TheResultsOfARhythmJudgePlayOfferOtherRulesButNoRhythmJudgeWithoutItsChart(ulong ruleset)
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-rescore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var rulesets = new RulesetLibrary(root).ListAll().ToList();
                Assert.That(rulesets, Has.Count.GreaterThan(1));
                var session = new ResultsLiveRescoreSession();

                session.Configure(RhythmJudgeReplay(ruleset), System.Array.Empty<VsrgNoteEntry>(), rulesets);

                Assert.That(session.IsAvailable, Is.True);
                Assert.That(session.AvailableNames, Has.None.Contains("Rhythm Judge"));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
