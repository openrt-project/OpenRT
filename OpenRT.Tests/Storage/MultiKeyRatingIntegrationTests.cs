using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class MultiKeyRatingIntegrationTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-mk-int-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void RatingCacheRatesAreThoseOfThisBuild()
        {
            var expectedRates = Enumerable.Range(0, RatingBlobCodec.GridSpeedCount)
                .Select(RatingBlobCodec.SpeedAtIndex)
                .ToArray();
            Assert.That(RatingCache.Rates, Is.EqualTo(expectedRates));
            Assert.That(RatingCache.Rates, Has.Count.EqualTo(31));
            Assert.That(RatingCache.Rates[0], Is.EqualTo(0.50));
            Assert.That(RatingCache.Rates[^1], Is.EqualTo(2.00));

            using var db = OpenRtDatabase.Open(root);
            using var conn = db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version;";
            long userVersion = Convert.ToInt64(cmd.ExecuteScalar());
            Assert.That(userVersion, Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
        }

        [Test]
        public void VsrgSkillsetsRoundTripAndCalcVersionInvalidationLeavesTypingUntouched()
        {
            const string typingFp = "typing-fp-v1";
            string official = OfficialFormulas.FormulaVersion;
            const string sharedKey = "pack.ortm|chart.json";
            const string hash4k = "1111111111111111111111111111111111111111111111111111111111111111";
            const string hash7k1 = "2222222222222222222222222222222222222222222222222222222222222222";

            var typingRatings = MakeRatings(rr1x: 21.4, sr1x: 6.1, chartHash: "", skillsets1x: null);
            var sk4k = new SkillsetRatings(16.4, 15.1, 11.8, 14.2, 12.0, 10.6, 13.5, 0.0);
            var sk7k1 = new SkillsetRatings(15.2, 13.0, 12.4, 14.8, 11.1, 10.5, 15.7, 19.3);
            var vsrg4kRatings = MakeRatings(rr1x: 16.4, sr1x: 16.4, chartHash: hash4k, skillsets1x: sk4k);
            var vsrg7k1Ratings = MakeRatings(rr1x: 19.3, sr1x: 19.3, chartHash: hash7k1, skillsets1x: sk7k1);
            var baselineRatings = MakeRatings(rr1x: 12.0, sr1x: 12.0, chartHash: hash4k, skillsets1x: null);

            var scope4k = RatingScope.For(KeymodeKey.Vsrg(4), "1");
            var scope7k1 = RatingScope.For(KeymodeKey.Vsrg(8, 1UL), "1");
            var scopeBaseline = RatingScope.For(KeymodeKey.Vsrg(4), "1", VsrgBaselineRatingCalculator.Instance);

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new RatingStore(db);
                store.SaveChanges(RatingScope.Typing, new Dictionary<string, ChartRatings> { [sharedKey] = typingRatings }, Array.Empty<string>(), typingFp, official);
                store.SaveChanges(scope4k, new Dictionary<string, ChartRatings> { [sharedKey] = vsrg4kRatings }, Array.Empty<string>());
                store.SaveChanges(scope7k1, new Dictionary<string, ChartRatings> { [sharedKey] = vsrg7k1Ratings }, Array.Empty<string>());
                store.SaveChanges(scopeBaseline, new Dictionary<string, ChartRatings> { [sharedKey] = baselineRatings }, Array.Empty<string>());
            }

            using var reopened = OpenRtDatabase.Open(root);
            var readStore = new RatingStore(reopened);

            RatingKey sharedRk = RatingKey.FromString(sharedKey);
            RatingKey typingRk = sharedRk;
            RatingKey vsrg4kRk = sharedRk;
            RatingKey vsrg7k1Rk = sharedRk;
            RatingKey baselineRk = sharedRk;

            var loadedTyping = readStore.LoadValid(typingFp, official, RatingCache.Rates);
            Assert.That(loadedTyping, Contains.Key(typingRk));
            Assert.That(loadedTyping[typingRk].RatingAt(1.0)!.Rr, Is.EqualTo(21.4).Within(0.001));
            Assert.That(loadedTyping[typingRk].RatingAt(1.0)!.Skillsets, Is.Null);

            var loaded4k = readStore.LoadValid(scope4k, RatingCache.Rates);
            Assert.That(loaded4k, Contains.Key(vsrg4kRk));
            Assert.That(loaded4k[vsrg4kRk].RatingAt(1.0)!.Skillsets, Is.EqualTo(sk4k));
            Assert.That(loaded4k[vsrg4kRk].RatingAt(1.5)!.Skillsets, Is.EqualTo(sk4k.Scale(1.25)));

            var loadedAllMk = readStore.LoadValidForEngine(RatingCatalog.ManiaMultiKeyEngine, "1", RatingCache.Rates);
            Assert.That(loadedAllMk, Has.Count.EqualTo(2));
            var entry7k1 = loadedAllMk.Single(x => x.Calculator.Id == "mania-7k1");
            Assert.That(entry7k1.RatingKey, Is.EqualTo(vsrg7k1Rk));
            Assert.That(entry7k1.Ratings.RatingAt(1.0)!.Skillsets, Is.EqualTo(sk7k1));

            var loadedBaseline = readStore.LoadValid(scopeBaseline, RatingCache.Rates);
            Assert.That(loadedBaseline, Contains.Key(baselineRk));
            Assert.That(loadedBaseline[baselineRk].RatingAt(1.0)!.Skillsets, Is.Null);

            // Bumping calc_version invalidates only the bumped VSRG calculator scope; Typing and baseline stay intact.
            var scope4kV2 = scope4k with { CalcVersion = "2" };
            Assert.That(readStore.LoadValid(scope4kV2, RatingCache.Rates), Is.Empty);
            Assert.That(readStore.LoadValid(typingFp, official, RatingCache.Rates), Contains.Key(typingRk));
            Assert.That(readStore.LoadValid(scopeBaseline, RatingCache.Rates), Contains.Key(baselineRk));
        }

        [Test]
        public void TryLoadSkillsetsByChartHashMatchesExactRateAndFallsBackToClosestCachedRate()
        {
            const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            var sk075 = new SkillsetRatings(10.0, 9.0, 8.0, 9.5, 7.5, 7.0, 8.5, 0.0);
            var sk100 = new SkillsetRatings(14.0, 12.5, 11.0, 13.0, 10.5, 9.5, 11.5, 0.0);
            var sk150 = new SkillsetRatings(20.0, 18.0, 16.0, 18.5, 15.0, 14.0, 16.5, 0.0);
            var ratings = new ChartRatings
            {
                Length = 2048,
                WriteTicks = 123456,
                ChartHash = hash,
                At =
                {
                    new RateRating { Rate = 0.75, Rr = 10.0, RrStatus = RatingStatus.Rated, Sr = 10.0, Skillsets = sk075 },
                    new RateRating { Rate = 1.0, Rr = 14.0, RrStatus = RatingStatus.Rated, Sr = 14.0, Skillsets = sk100 },
                    new RateRating { Rate = 1.5, Rr = 20.0, RrStatus = RatingStatus.Rated, Sr = 20.0, Skillsets = sk150 }
                }
            };
            var scope = new RatingScope(GameMode.Vsrg, 4, MultiKeyRatingCalculator.DefaultCalcId, MultiKeyRatingCalculator.DefaultCalcVersion);

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            store.SaveChanges(scope, new Dictionary<string, ChartRatings> { [hash] = ratings }, Array.Empty<string>());

            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 0.75), Is.EqualTo(sk075));
            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 1.0), Is.EqualTo(sk100));
            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 1.5), Is.EqualTo(sk150));

            // Closest-rate fallback for uncached playback rates.
            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 1.2), Is.EqualTo(sk100));
            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 1.4), Is.EqualTo(sk150));

            // Mismatched version, mode, empty hash, or unknown hash return null.
            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Vsrg, 4, scope.CalcId, "99", 1.0), Is.Null);
            Assert.That(store.TryLoadSkillsetsByChartHash(hash, GameMode.Typing, 41, RatingStore.TypingCalcId, "", 1.0), Is.Null);
            Assert.That(store.TryLoadSkillsetsByChartHash("", GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 1.0), Is.Null);
            Assert.That(store.TryLoadSkillsetsByChartHash("bbbbbbbb", GameMode.Vsrg, 4, scope.CalcId, scope.CalcVersion, 1.0), Is.Null);
        }

        [Test]
        public void RatingCacheCapturesPersistsAndReloadsVsrgSkillsetsWithoutRerating()
        {
            string archivePath = Path.Combine(root, "stream-4k.ortm");
            File.WriteAllText(archivePath, "dummy-vsrg-archive");
            var set = new BeatmapSet { SetKey = "stream-4k", ArchivePath = archivePath, FolderPath = root };
            var diff = BuildLoaded4kChart("4K Hard", noteCount: 64);
            diff.ParentSet = set;
            diff.EntryName = "stream-4k.json";
            set.Difficulties.Add(diff);

            var expected1x = MultiKeyRatingCalculator.Instance.CalculateBreakdown(diff, 1.0);
            Assert.That(expected1x.Overall, Is.GreaterThan(0.0));
            Assert.That(expected1x.Skillsets.HasAnyPositive, Is.True);

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new RatingStore(db);
                using var cache = new RatingCache(store, workers: 1, persist: true);
                cache.RateNow(diff);
                cache.Save();

                var cachedSkillsets = cache.TryGetSkillsets(diff, 1.0);
                Assert.That(cachedSkillsets, Is.EqualTo(expected1x.Skillsets));

                var byHash = store.TryLoadSkillsetsByChartHash(
                    diff.ChartHash,
                    GameMode.Vsrg,
                    4,
                    MultiKeyRatingCalculator.DefaultCalcId,
                    MultiKeyRatingCalculator.DefaultCalcVersion,
                    1.0);
                AssertSkillsetsClose(byHash, expected1x.Skillsets);
            }

            int raterCalls = 0;
            using var reopened = OpenRtDatabase.Open(root);
            var reopenedStore = new RatingStore(reopened);
            // Seed a legacy vsrg-baseline row for the same rating key to verify RatingCache.Load() keeps mania-4k first.
            reopenedStore.SaveChanges(
                new RatingScope(GameMode.Vsrg, 4, VsrgBaselineRatingCalculator.DefaultCalcId, VsrgBaselineRatingCalculator.DefaultCalcVersion),
                new Dictionary<string, ChartRatings> { [RatingKey.FromDifficulty(diff).ToHex()] = MakeRatings(5.0, 5.0, diff.ChartHash, null) },
                Array.Empty<string>());
            using var reloaded = new RatingCache(
                reopenedStore,
                workers: 1,
                persist: false,
                rater: d => { Interlocked.Increment(ref raterCalls); return RatingCache.Rate(d); });
            reloaded.Start(new[] { set });
            Assert.That(raterCalls, Is.EqualTo(0));
            Assert.That(reloaded.TryGetSkillsets(diff, 1.0), Is.Not.Null);
            AssertSkillsetsClose(reloaded.TryGetSkillsets(diff, 1.0), expected1x.Skillsets);
        }

        [Test]
        public void TryLoadSkillsetsByChartHashDistinguishesSameChartHashChartsSavedViaRatingCache()
        {
            string archiveA = Path.Combine(root, "same-notes-a.ortm");
            string archiveB = Path.Combine(root, "same-notes-b.ortm");
            File.WriteAllText(archiveA, "same-notes-a");
            File.WriteAllText(archiveB, "same-notes-b");

            var setA = new BeatmapSet
            {
                SetKey = "same-a",
                ArchivePath = archiveA,
                FolderPath = root,
                Meta = new BeatmapMeta { Bpm = 140.0, TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 140.0 } } }
            };
            var setB = new BeatmapSet
            {
                SetKey = "same-b",
                ArchivePath = archiveB,
                FolderPath = root,
                Meta = new BeatmapMeta { Bpm = 200.0, TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 200.0 } } }
            };

            var diffA = BuildLoaded4kChart("4K Slow OD5", noteCount: 48);
            diffA.OverallDifficulty = 5.0;
            diffA.ParentSet = setA;
            diffA.EntryName = "chart-a.json";
            diffA.RatingHash = RatingHash.Of(diffA, setA.Meta);
            setA.Difficulties.Add(diffA);

            var diffB = BuildLoaded4kChart("4K Fast OD9", noteCount: 48);
            diffB.OverallDifficulty = 9.0;
            diffB.ParentSet = setB;
            diffB.EntryName = "chart-b.json";
            diffB.RatingHash = RatingHash.Of(diffB, setB.Meta);
            setB.Difficulties.Add(diffB);

            Assert.That(diffA.ChartHash, Is.EqualTo(diffB.ChartHash));
            Assert.That(diffA.RatingHash, Is.Not.EqualTo(diffB.RatingHash));
            RatingKey keyA = RatingKey.FromDifficulty(diffA);
            RatingKey keyB = RatingKey.FromDifficulty(diffB);
            Assert.That(keyA.MatchesSuffixHex(diffA.RatingHash), Is.True);
            Assert.That(keyA.MatchesSuffixHex(diffB.RatingHash), Is.False);
            Assert.That(keyB.MatchesSuffixHex(diffB.RatingHash), Is.True);

            // Mutating OD, BPM, or using non-finite OD must still change the input digest in bytes 24..31.
            diffA.OverallDifficulty = 6.5;
            Assert.That(RatingKey.FromDifficulty(diffA), Is.Not.EqualTo(keyA));
            Assert.That(RatingKey.FromDifficulty(diffA).MatchesSuffixHex(diffA.RatingHash), Is.True);
            diffA.OverallDifficulty = double.NaN;
            Assert.That(RatingKey.FromDifficulty(diffA), Is.Not.EqualTo(keyA));
            diffA.OverallDifficulty = 5.0;
            Assert.That(RatingKey.FromDifficulty(diffA), Is.EqualTo(keyA));

            var skA = new SkillsetRatings(11.5, 10.2, 9.4, 10.8, 8.9, 8.1, 9.7, 0.0);
            var skB = new SkillsetRatings(24.5, 22.1, 19.3, 21.4, 18.2, 17.6, 20.8, 0.0);

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            using (var cache = new RatingCache(
                store,
                workers: 1,
                persist: true,
                rater: d => ReferenceEquals(d, diffA)
                    ? MakeRatings(11.5, 11.5, d.ChartHash, skA)
                    : MakeRatings(24.5, 24.5, d.ChartHash, skB)))
            {
                cache.RateNow(diffA);
                cache.RateNow(diffB);
                cache.Save();
            }

            var loadedA = store.TryLoadSkillsetsByChartHash(diffA.ChartHash, KeymodeKey.Vsrg(4), 1.0, diffA.RatingHash);
            var loadedB = store.TryLoadSkillsetsByChartHash(diffB.ChartHash, KeymodeKey.Vsrg(4), 1.0, diffB.RatingHash);
            AssertSkillsetsClose(loadedA, skA);
            AssertSkillsetsClose(loadedB, skB);
        }

        [Test]
        public void SiblingCalculatorsAndWantedLayoutsSharingRatingKeyDoNotEvictEachOther()
        {
            string archivePath = Path.Combine(root, "sibling-unidentified.ortm");
            File.WriteAllText(archivePath, "sibling-unidentified-payload");
            var info = new FileInfo(archivePath);

            var set = new BeatmapSet { SetKey = "sib", ArchivePath = archivePath, FolderPath = root };
            var diff4k = BuildLoaded4kChart("4K Unidentified", noteCount: 32);
            diff4k.ChartHash = "";
            diff4k.RatingHash = "";
            diff4k.ParentSet = set;
            diff4k.EntryName = "shared.json";

            var diff7k = BuildLoaded4kChart("7K Unidentified", noteCount: 32);
            diff7k.KeyCount = 7;
            diff7k.ChartHash = "";
            diff7k.RatingHash = "";
            diff7k.ParentSet = set;
            diff7k.EntryName = "shared.json";
            set.Difficulties.Add(diff4k);
            set.Difficulties.Add(diff7k);

            RatingKey sharedRk = RatingKey.FromDifficulty(diff4k);
            Assert.That(sharedRk.Length, Is.EqualTo(RatingKey.ShortLength));
            Assert.That(RatingKey.FromDifficulty(diff7k), Is.EqualTo(sharedRk));

            var baselineScope = RatingScope.For(KeymodeKey.Vsrg(4), engineOverride: VsrgBaselineRatingCalculator.Instance);
            var baselineRatings = MakeRatings(9.5, 9.5, "", null);
            baselineRatings.Length = info.Length;
            baselineRatings.WriteTicks = info.LastWriteTimeUtc.Ticks;

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);

            // Seed mania-4k-baseline under the exact same place-based RatingKey, and rate mania-4k + mania-7k via RatingCache.
            store.SaveChanges(baselineScope.ToCalcInfo(), new Dictionary<RatingKey, ChartRatings> { [sharedRk] = baselineRatings }, Array.Empty<RatingKey>());
            using (var seed = new RatingCache(
                store,
                workers: 1,
                persist: true,
                rater: d =>
                {
                    var r = MakeRatings(d.KeyCount == 4 ? 14.0 : 19.0, d.KeyCount == 4 ? 14.0 : 19.0, "", null);
                    r.Length = info.Length;
                    r.WriteTicks = info.LastWriteTimeUtc.Ticks;
                    return r;
                }))
            {
                seed.Start(new[] { set });
                HangGuard.Until(() => !seed.Busy, "seed rating cache to finish");
                seed.Save();
            }

            // Reopen and Start with both layouts wanted: neither mania-4k-baseline nor the two wanted layouts may be evicted.
            int raterCalls = 0;
            using (var reloaded = new RatingCache(
                store,
                workers: 1,
                persist: true,
                rater: d =>
                {
                    Interlocked.Increment(ref raterCalls);
                    return MakeRatings(1.0, 1.0, "", null);
                }))
            {
                reloaded.Start(new[] { set });
                HangGuard.Until(() => !reloaded.Busy, "reloaded rating cache to finish");
                reloaded.Save();

                Assert.That(raterCalls, Is.EqualTo(0));
                Assert.That(reloaded.RatingAt(diff4k, 1.0)!.Rr, Is.EqualTo(14.0).Within(0.001));
                Assert.That(reloaded.RatingAt(diff7k, 1.0)!.Rr, Is.EqualTo(19.0).Within(0.001));
            }

            Assert.That(store.LoadValid(baselineScope, RatingCache.Rates), Contains.Key(sharedRk));
            Assert.That(store.LoadValid(RatingScope.For(KeymodeKey.Vsrg(4)), RatingCache.Rates), Contains.Key(sharedRk));
            Assert.That(store.LoadValid(RatingScope.For(KeymodeKey.Vsrg(7)), RatingCache.Rates), Contains.Key(sharedRk));
        }

        [Test]
        public void AChartReadDifferentlyFromAnUnchangedFileIsRatedAgain()
        {
            string archivePath = Path.Combine(root, "reread-4k.ortm");
            File.WriteAllText(archivePath, "dummy-vsrg-archive");
            var set = new BeatmapSet { SetKey = "reread-4k", ArchivePath = archivePath, FolderPath = root };
            var diff = BuildLoaded4kChart("4K Hard", noteCount: 64);
            diff.ParentSet = set;
            diff.EntryName = "reread-4k.json";
            set.Difficulties.Add(diff);

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            using (var first = new RatingCache(store, workers: 1, persist: true))
            {
                first.RateNow(diff);
                first.Save();
            }

            int raterCalls = 0;
            using var cache = new RatingCache(store, workers: 1, persist: true,
                rater: d => { Interlocked.Increment(ref raterCalls); return RatingCache.Rate(d); });
            void StartAndWait()
            {
                cache.Start(new[] { set });
                HangGuard.Until(() => !cache.Busy, "the cache to finish rating");
                cache.Save();
            }

            diff.ChartHash = new string('b', 64);
            StartAndWait();

            Assert.That(raterCalls, Is.EqualTo(1));
            Assert.That(store.TryLoadSkillsetsByChartHash(diff.ChartHash, GameMode.Vsrg, 4,
                MultiKeyRatingCalculator.DefaultCalcId, MultiKeyRatingCalculator.DefaultCalcVersion, 1.0), Is.Not.Null);

            // Without an identity the chart is rated by its place, and the rating of its notes stays for when it has one.
            diff.ChartHash = "";
            StartAndWait();
            diff.ChartHash = new string('b', 64);
            StartAndWait();

            Assert.That(raterCalls, Is.EqualTo(2));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        public void PlayEvaluatorComputesVsrgRhythmScoreMatchingMultiKeyPerformanceFormula(ulong rulesetId)
        {
            var diff = BuildLoaded4kChart("4K Eval Test", noteCount: 48);
            var events = new List<OrtrEvent>(diff.Notes.Count * 2);
            for (int i = 0; i < diff.Notes.Count; i++)
            {
                var note = diff.Notes[i];
                long hitTicks = note.StartTime.Ticks + (i % 3 == 0 ? InputTiming.MillisecondsToTicks(8.0) : 0L);
                events.Add(new OrtrEvent { TimeTicks = hitTicks, Key = note.Column, Kind = OrtrEventKind.Press });
                events.Add(new OrtrEvent { TimeTicks = hitTicks + InputTiming.MillisecondsToTicks(40.0), Key = note.Column, Kind = OrtrEventKind.Release });
            }

            var replay = new OrtrReplay
            {
                ChartHashHex = diff.ChartHash,
                ChartName = diff.Name,
                Ruleset = rulesetId,
                RulesVersion = OrtrPackage.CurrentRulesVersionFor(rulesetId)!,
                KeyCount = 4,
                ScratchMask = 0UL,
                RatePermille = 1000,
                Events = events
            };

            var eval = PlayEvaluator.EvaluateDetailed(
                replay,
                $"Replays/2026-12/vsrg-{rulesetId}.ortr",
                new string('a', 64),
                512L,
                1000L,
                difficulty: diff);

            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.Record.Mode, Is.EqualTo(GameMode.Vsrg));
            Assert.That(eval.Record.RhythmScore, Is.Not.Null);
            Assert.That(eval.Record.RhythmScore!.Value, Is.GreaterThan(0.0));

            var expectedBreakdown = MultiKeyRatingCalculator.Instance.CalculateBreakdown(diff, 1.0);
            var expectedPerf = VsrgPerformanceCalculator.Calculate(expectedBreakdown, eval.Record.R7Accuracy);
            Assert.That(eval.Record.RhythmScore!.Value, Is.EqualTo(expectedPerf.Overall).Within(1e-9));
        }

        [Test]
        public void EndToEndProfileSummaryServiceAggregatesSqlitePlaysAndCachedSkillsetsByMode()
        {
            const string hash4k = "4444444444444444444444444444444444444444444444444444444444444444";
            const string hash7k1 = "5555555555555555555555555555555555555555555555555555555555555555";
            const string hashTyping = "6666666666666666666666666666666666666666666666666666666666666666";

            var sk4k = new SkillsetRatings(16.0, 14.0, 11.0, 13.0, 12.0, 10.0, 12.5, 0.0);
            var sk7k1 = new SkillsetRatings(15.0, 13.5, 12.0, 14.0, 11.5, 10.5, 15.5, 20.0);

            using var db = OpenRtDatabase.Open(root);
            var ratingStore = new RatingStore(db);
            var playStore = new PlayStore(db);

            ratingStore.SaveChanges(
                RatingScope.For(KeymodeKey.Vsrg(4)),
                new Dictionary<string, ChartRatings> { [hash4k] = MakeRatings(16.0, 16.0, hash4k, sk4k) },
                Array.Empty<string>());
            ratingStore.SaveChanges(
                RatingScope.For(KeymodeKey.Vsrg(8, 1UL)),
                new Dictionary<string, ChartRatings> { [hash7k1] = MakeRatings(20.0, 20.0, hash7k1, sk7k1) },
                Array.Empty<string>());

            playStore.UpsertAsync(MakePlay("Replays/4k.ortr", hash4k, "Stream Sprint [4K]", GameMode.Vsrg, 4, 0UL, accuracy: 93.0, rhythmScore: 16.0)).GetAwaiter().GetResult();
            playStore.UpsertAsync(MakePlay("Replays/7k1.ortr", hash7k1, "Turntable Rush [7K+1]", GameMode.Vsrg, 8, 1UL, accuracy: 100.0, rhythmScore: 25.0)).GetAwaiter().GetResult();
            playStore.UpsertAsync(MakePlay("Replays/rt.ortr", hashTyping, "Typing Aria", GameMode.Typing, 41, 0UL, accuracy: 98.5, rhythmScore: 22.0)).GetAwaiter().GetResult();

            var provider = new RatingStoreSkillsetProvider(ratingStore);
            var service = new ProfileSummaryService(playStore, provider, clock: () => new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

            var summary4k = service.GetModeSummary(KeymodeKey.Vsrg(4));
            Assert.That(summary4k.TotalPlays, Is.EqualTo(1));
            Assert.That(summary4k.OverallRating, Is.EqualTo(16.0).Within(1e-9));
            Assert.That(summary4k.Skillsets, Has.Count.EqualTo(7));
            Assert.That(summary4k.Skillsets.Any(b => b.Label == ProfileSkillsetLabels.Scratch), Is.False);
            Assert.That(summary4k.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Stream).Value, Is.EqualTo(16.0).Within(1e-9));

            var summary7k1 = service.GetModeSummary(KeymodeKey.Vsrg(8, 1UL));
            Assert.That(summary7k1.TotalPlays, Is.EqualTo(1));
            Assert.That(summary7k1.OverallRating, Is.EqualTo(25.0).Within(1e-9));
            Assert.That(summary7k1.Skillsets, Has.Count.EqualTo(8));
            // 100% accuracy yields 1.25x performance multiplier -> 20.0 * 1.25 = 25.0 Scratch.
            Assert.That(summary7k1.Skillsets.Single(b => b.Label == ProfileSkillsetLabels.Scratch).Value, Is.EqualTo(25.0).Within(1e-9));

            var summaryTyping = service.GetModeSummary(KeymodeKey.Typing);
            Assert.That(summaryTyping.TotalPlays, Is.EqualTo(1));
            Assert.That(summaryTyping.OverallRating, Is.EqualTo(22.0).Within(1e-9));
            Assert.That(summaryTyping.Skillsets, Is.Empty);
        }

        [Test]
        public void HeroSkillsetStripAndCtrlPInputRoutingWorkEndToEnd()
        {
            var sk4k = new SkillsetRatings(16.4, 15.1, 11.8, 14.2, 12.0, 10.6, 13.5, 25.0);
            Assert.That(
                PreviewScreens.FormatTopSkillsetsStrip(KeymodeKey.Vsrg(4), sk4k),
                Is.EqualTo("Stream 16.4 · Jumpstream 15.1 · Stamina 14.2"));

            var sk7k1 = new SkillsetRatings(16.4, 15.1, 11.8, 14.2, 12.0, 10.6, 13.5, 19.8);
            Assert.That(
                PreviewScreens.FormatTopSkillsetsStrip(KeymodeKey.Vsrg(8, 1UL), sk7k1),
                Is.EqualTo("Scratch 19.8 · Stream 16.4 · Jumpstream 15.1"));

            Assert.That(PreviewScreens.FormatTopSkillsetsStrip(KeymodeKey.Typing, sk7k1), Is.EqualTo(""));

            var diff4k = BuildLoaded4kChart("4K Hero", noteCount: 16);
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Hero Song", ArtistName = "Artist" }, Difficulties = new List<BeatmapDifficulty> { diff4k } };
            diff4k.ParentSet = set;
            var preview = PreviewData.FromSets(new[] { set }, images: null, skillsetsOf: _ => sk4k);
            Assert.That(preview.Charts[0].Skillsets, Is.EqualTo(sk4k));

            using var profileScreen = new ProfileScreen(new ProfileScreenEnvironment
            {
                LoadSummary =
                    (km, _) => System.Threading.Tasks.Task.FromResult(new ProfileModeSummary(km, 0, null, null, null, Array.Empty<ProfileSkillsetBar>(), Array.Empty<ProfileTopPlayRow>()))
            });
            var skinManager = new SkinManager(Path.Combine(root, "Skins"));
            using var audioManager = new AudioManager();
            var host = new ProfileRoutingHost(profileScreen, new VolumeControlState(new AudioVolumeLevels(audioManager)));
            var modManager = new ModManager();
            var env = new SettingsEnvironment(skinManager, audioManager, () => new[] { "default" }, () => "default", _ => { }, () => false, () => { }, () => { }, () => { }, modManager);
            var settings = new SettingsScreen(env, () => { });
            var sidebar = new SettingsSidebar(env, () => { }, (_, _) => { });
            var mods = new ModSelectScreen(modManager, skinManager.RhythmJudgeLevel);
            var stack = GameInputLayout.Create(host, settings, sidebar, mods, profile: profileScreen);

            Assert.That(profileScreen.IsOpen, Is.False);
            stack.KeyDown(new TimestampedKeyEvent(Key.P, true, ModifierKeys.Control, 10.0));
            Assert.That(profileScreen.IsOpen, Is.True);

            // Song Select confirmation is blocked while profile page is open.
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, true, ModifierKeys.None, 20.0));
            Assert.That(host.Confirmed, Is.False);

            // Ctrl+P closes the open profile page; Esc also closes it after reopening.
            stack.KeyDown(new TimestampedKeyEvent(Key.P, true, ModifierKeys.Control, 30.0));
            Assert.That(profileScreen.IsOpen, Is.False);

            stack.KeyDown(new TimestampedKeyEvent(Key.P, true, ModifierKeys.Control, 40.0));
            Assert.That(profileScreen.IsOpen, Is.True);
            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, true, ModifierKeys.None, 50.0));
            Assert.That(profileScreen.IsOpen, Is.False);
        }

        private static void AssertSkillsetsClose(SkillsetRatings? actual, SkillsetRatings expected)
        {
            Assert.That(actual, Is.Not.Null);
            for (int i = 0; i < SkillsetRatings.Count; i++)
            {
                var id = (SkillsetId)i;
                Assert.That(actual!.Value[id], Is.EqualTo(expected[id]).Within(0.001), id.ToString());
            }
        }

        private static ChartRatings MakeRatings(double rr1x, double sr1x, string chartHash, SkillsetRatings? skillsets1x) => new()
        {
            Length = 1024,
            WriteTicks = 638_700_000_000_000_000L,
            ChartHash = chartHash,
            At = RatingCache.Rates.Select(rate =>
            {
                double factor = Math.Abs(rate - 1.5) <= ChartRatings.RateTolerance ? 1.25 : rate;
                return new RateRating
                {
                    Rate = rate,
                    Rr = rr1x * factor,
                    RrStatus = RatingStatus.Rated,
                    Sr = sr1x * factor,
                    Skillsets = skillsets1x?.Scale(factor)
                };
            }).ToList()
        };

        private static PlayRecord MakePlay(
            string replayPath,
            string chartHash,
            string chartName,
            GameMode mode,
            int keyCount,
            ulong scratchMask,
            double accuracy,
            double rhythmScore) => new()
            {
                ReplayPath = replayPath,
                ReplaySha256 = new string('f', 64),
                FileLength = 256,
                WriteTicks = 1000,
                ChartHash = chartHash,
                ChartName = chartName,
                Mode = mode,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                PlayedAtUtc = "2026-12-21T10:00:00Z",
                Score = 950_000,
                Accuracy = accuracy,
                AccuracyE5 = (long)Math.Round(accuracy * 100_000.0),
                MaxCombo = 200,
                Grade = "S",
                Marvelous = 180,
                Perfect = 20,
                OverallDifficulty = 8.0,
                RatePermille = 1000,
                RhythmScore = rhythmScore,
                R7Version = R7Evaluator.Version,
                R7Grade = "S",
                R7Accuracy = accuracy,
                R7AccuracyE5 = (long)Math.Round(accuracy * 100_000.0)
            };

        private static BeatmapDifficulty BuildLoaded4kChart(string name, int noteCount)
        {
            var notes = new List<HitNote>(noteCount);
            for (int i = 0; i < noteCount; i++)
            {
                double t = 1000.0 + i * 100.0;
                notes.Add(new HitNote
                {
                    Column = (byte)(i % 4),
                    StartTime = ChartTime.FromMilliseconds(t),
                    EndTime = ChartTime.FromMilliseconds(t),
                    TypeString = "tap"
                });
            }
            var diff = new BeatmapDifficulty
            {
                Name = name,
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                ScratchMask = 0UL,
                OverallDifficulty = 8.0,
                ChartHash = "7777777777777777777777777777777777777777777777777777777777777777",
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = ChartTime.FromMilliseconds(0), Bpm = 150.0 } },
                Notes = notes
            };
            diff.Summarize();
            return diff;
        }

        private sealed class ProfileRoutingHost : IGameInputHost
        {
            private readonly ProfileScreen profile;
            public bool Confirmed { get; private set; }
            public ProfileRoutingHost(ProfileScreen profile, VolumeControlState volume)
            {
                this.profile = profile;
                Volume = volume;
            }
            public ScreenState CurrentScreen => ScreenState.SongSelect;
            public Vector2 ToCanvas(Vector2 p, float w, float h) => p;
            public void RequestScreenshot() { }
            public void CycleWindowMode() { }
            public VolumeControlState Volume { get; }
            public VolumeHit VolumeHitAt(Vector2 p) => VolumeHit.Outside;
            public bool ToggleGallery() => false;
            public bool GalleryOpen => false;
            public void CloseGallery() { }
            public void HandleGalleryKey(Key key) { }
            public bool SettingsOpen => false;
            public bool SkinEditorOpen => false;
            public SkinEditorScreen SkinEditor => null!;
            public void OpenSettings() { }
            public void CloseSettings() { }
            public bool SettingsSidebarOpen => false;
            public void OpenSettingsSidebar() { }
            public void CloseSettingsSidebar() { }
            public bool HasSearchQuery => false;
            public void TypeSearch(char c) { }
            public void EraseSearch(bool w) { }
            public void ClearSearch() { }
            public void CycleSort() { }
            public void RefreshLibrary() { }
            public void OpenMods() { }
            public void MoveSelection(int d, bool r) { }
            public void ConfirmSelection() => Confirmed = true;
            public void MoveSongSelectFocus(int d) { }
            public bool ActivateSongSelectButton() => false;
            public bool MoveSongSelectDifficulty(int d) => false;
            public void PressSongSelect(Vector2 p, double t) { }
            public void MoveSongSelectPointer(Vector2 p, double t) { }
            public void ReleaseSongSelect(Vector2 p, double t) { }
            public void ScrollSongList(float n) { }
            public void ToggleProfile()
            {
                if (profile.IsOpen) profile.Close();
                else profile.Open(KeymodeKey.Vsrg(4));
            }
            public void ReturnToSongSelect() { }
            public void MoveResultsFocus(int d) { }
            public void ActivateResultsFocus() { }
            public void MoveResultsPointer(Vector2 p) { }
            public void RetryPlay() { }
            public void ClickResults(Vector2 p) { }
            public bool IsAutoplay => false;
            public bool TrySkipIntro() => false;
            public bool IsOverSkipButton(Vector2 p) => false;
            public Key? FreeTypingKey => null;
            public bool IsFreeTypingOpen => false;
            public bool ToggleFreeTyping(in TimestampedKeyEvent e) => false;
            public void PlayfieldText(char c) { }
            public void DropTextOfKey(in TimestampedKeyEvent e) { }
            public void PlayfieldKeyDown(in TimestampedKeyEvent e) { }
            public void PlayfieldKeyUp(in TimestampedKeyEvent e) { }
            public void HoldKeyDown(HoldAction a, bool r, double t) { }
            public void HoldKeyUp(HoldAction a, double t) { }
            public bool IsPaused => false;
            public PauseMenu PauseMenu => null!;
            public void ResumePlay() { }
        }
    }
}
