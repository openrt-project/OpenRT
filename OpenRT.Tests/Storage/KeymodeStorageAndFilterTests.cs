using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Formats;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class KeymodeStorageAndFilterTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-keymode-storage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void SchemaV2ToV3MigrationPreservesTypingChartsRatingsAndPlays()
        {
            string migrateDir = Path.Combine(root, "v2-migrate");
            Directory.CreateDirectory(migrateDir);
            string dbPath = OpenRtDatabase.PathIn(migrateDir);
            SeedAuthenticV2Database(dbPath);

            using var db = OpenRtDatabase.Open(migrateDir, writable: true);
            using var conn = db.CreateConnection();

            Assert.That(ScalarLong(conn, "PRAGMA user_version;"), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(ReadColumns(conn, "charts"), Is.SupersetOf(new[] { "mode", "key_count", "scratch_mask", "mine_count" }));
            Assert.That(ReadColumns(conn, "plays"), Is.SupersetOf(new[] { "mode", "key_count", "scratch_mask" }));
            Assert.That(ReadColumns(conn, "chart_ratings"), Is.SupersetOf(new[] { "mode", "key_count", "calc_id", "calc_version" }));

            var indexes = ReadStrings(conn, "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_autoindex_%';");
            Assert.That(indexes, Is.SupersetOf(new[] { "idx_charts_mode_keys", "idx_plays_chart_ruleset_keys_score", "idx_chart_ratings_hash" }));

            // Existing Typing chart survives with defaults (mode=0, key_count=41, scratch_mask=0, mine_count=0).
            var libraryStore = new LibraryStore(db);
            var entries = libraryStore.LoadEntries();
            Assert.That(entries, Contains.Key("/songs/legacy-typing.ortm"));
            var legacyDiff = entries["/songs/legacy-typing.ortm"].Difficulties.Single();
            Assert.That(legacyDiff.Name, Is.EqualTo("Insane"));
            Assert.That(legacyDiff.Mode, Is.EqualTo(GameMode.Typing));
            Assert.That(legacyDiff.KeyCount, Is.EqualTo(FormatKeys.KeyCount));
            Assert.That(legacyDiff.ScratchMask, Is.EqualTo(0UL));
            Assert.That(legacyDiff.MineCount, Is.EqualTo(0));

            // Existing Typing play survives with defaults.
            var playStore = new PlayStore(db);
            var play = playStore.GetBestPlayForChart("hash-typing-1");
            Assert.That(play, Is.Not.Null);
            Assert.That(play!.Mode, Is.EqualTo(GameMode.Typing));
            Assert.That(play.KeyCount, Is.EqualTo(FormatKeys.KeyCount));
            Assert.That(play.ScratchMask, Is.EqualTo(0UL));
            Assert.That(play.Score, Is.EqualTo(985_000L));

            // Existing Typing ratings (normal rates + failed sentinel) survive under calc_id='typing'.
            var ratingStore = new RatingStore(db);
            var loadedRatings = ratingStore.LoadValid("fp-v2", "off-v2", RatingCache.Rates);
            Assert.That(loadedRatings.Keys, Is.EquivalentTo(new[] { "legacy.ortm|insane.cbor", "broken.ortm|bad.cbor" }));
            Assert.That(loadedRatings["legacy.ortm|insane.cbor"].RatingAt(1.0)!.Rr, Is.EqualTo(24.5).Within(1e-9));
            Assert.That(loadedRatings["legacy.ortm|insane.cbor"].RatingAt(1.5)!.Sr, Is.EqualTo(7.2).Within(1e-9));
            Assert.That(loadedRatings["broken.ortm|bad.cbor"].Failed, Is.True);
        }

        [Test]
        public void LibraryStorePersistsAndRestoresKeymodeAndMineCountAcrossReopen()
        {
            const string archivePath = "/songs/keymode-pack.ortm";
            var entry = new ChartIndexEntry
            {
                SetKey = "keymode-pack",
                SourceKind = 1,
                Length = 4096,
                WriteTicks = 638_700_000_000_000_000L,
                Meta = new BeatmapMeta { SongName = "Keymode Pack", ArtistName = "Synth", Mapper = "Author", Bpm = 175.0 },
                Difficulties = new List<DifficultySummary>
                {
                    new()
                    {
                        EntryName = "typing.cbor", DiffId = "d-t", Name = "Typing", ChartHash = "h-t",
                        Mode = GameMode.Typing, KeyCount = 41, ScratchMask = 0UL, MineCount = 0, NoteCount = 400
                    },
                    new()
                    {
                        EntryName = "4k.cbor", DiffId = "d-4", Name = "4K Hard", ChartHash = "h-4",
                        Mode = GameMode.Vsrg, KeyCount = 4, ScratchMask = 0UL, MineCount = 12, NoteCount = 512
                    },
                    new()
                    {
                        EntryName = "7k1.cbor", DiffId = "d-71", Name = "7K+1 Another", ChartHash = "h-71",
                        Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = 1UL << 0, MineCount = 3, NoteCount = 900
                    }
                }
            };

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new LibraryStore(db);
                store.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [archivePath] = entry }, Array.Empty<string>());
            }

            using var reopened = OpenRtDatabase.Open(root);
            var reloaded = new LibraryStore(reopened).LoadEntries()[archivePath];
            var set = reloaded.ToSet(archivePath);

            Assert.That(set.Difficulties, Has.Count.EqualTo(3));
            Assert.That(set.Difficulties[0].Keymode, Is.EqualTo(KeymodeKey.Typing));
            Assert.That(set.Difficulties[0].MineCount, Is.EqualTo(0));
            Assert.That(set.Difficulties[1].Keymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Assert.That(set.Difficulties[1].MineCount, Is.EqualTo(12));
            Assert.That(set.Difficulties[2].Keymode, Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));
            Assert.That(set.Difficulties[2].MineCount, Is.EqualTo(3));
            Assert.That(set.Difficulties.All(d => !d.IsLoaded), Is.True);
        }

        [Test]
        public async System.Threading.Tasks.Task PlayStoreIsolatesPersonalBestsLeaderboardsAndCountsAcrossRulesetAndKeyCount()
        {
            const string sharedHash = "chart-shared-hash-001";
            using var db = OpenRtDatabase.Open(root);
            var store = new PlayStore(db);

            await store.UpsertBatchAsync(new[]
            {
                MakePlay("replays/t-1.ortr", sharedHash, GameMode.Typing, 41, 0UL, (int)OrtrRuleset.OpenRt, 920_000, 97.5),
                MakePlay("replays/t-2.ortr", sharedHash, GameMode.Typing, 41, 0UL, (int)OrtrRuleset.OpenRt, 960_000, 99.1),
                MakePlay("replays/4k-cont-low.ortr", sharedHash, GameMode.Vsrg, 4, 0UL, (int)OrtrRuleset.VsrgContinuous, 880_000, 95.0),
                MakePlay("replays/4k-cont-hi.ortr", sharedHash, GameMode.Vsrg, 4, 0UL, (int)OrtrRuleset.VsrgContinuous, 991_000, 99.4),
                MakePlay("replays/4k-od.ortr", sharedHash, GameMode.Vsrg, 4, 0UL, (int)OrtrRuleset.VsrgTimedOd, 975_000, 98.8),
                MakePlay("replays/7k-cont.ortr", sharedHash, GameMode.Vsrg, 7, 0UL, (int)OrtrRuleset.VsrgContinuous, 940_000, 96.2),
                MakePlay("replays/7k1-cont.ortr", sharedHash, GameMode.Vsrg, 8, 1UL, (int)OrtrRuleset.VsrgContinuous, 955_000, 97.0)
            });

            var top4kCont = store.GetTopPlaysForChart(sharedHash, (int)OrtrRuleset.VsrgContinuous, keyCount: 4);
            Assert.That(top4kCont.Select(p => p.ReplayPath), Is.EqualTo(new[] { "replays/4k-cont-hi.ortr", "replays/4k-cont-low.ortr" }));
            Assert.That(store.GetBestPlayForChart(sharedHash, (int)OrtrRuleset.VsrgContinuous, 4)!.Score, Is.EqualTo(991_000));
            Assert.That(store.GetBestPlayForChart(sharedHash, (int)OrtrRuleset.VsrgTimedOd, 4)!.ReplayPath, Is.EqualTo("replays/4k-od.ortr"));
            Assert.That(store.GetBestPlayForChart(sharedHash, (int)OrtrRuleset.VsrgContinuous, 7)!.ReplayPath, Is.EqualTo("replays/7k-cont.ortr"));
            Assert.That(store.GetBestPlayForChart(sharedHash, (int)OrtrRuleset.VsrgContinuous, 8, GameMode.Vsrg, 1UL)!.ReplayPath, Is.EqualTo("replays/7k1-cont.ortr"));
            Assert.That(store.GetBestPlayForChart(sharedHash, (int)OrtrRuleset.VsrgContinuous, 8, GameMode.Vsrg, 0UL), Is.Null);
            Assert.That(store.GetBestPlayForChart(sharedHash, (int)OrtrRuleset.OpenRt, 41)!.ReplayPath, Is.EqualTo("replays/t-2.ortr"));

            Assert.That(store.CountPlays(), Is.EqualTo(7L));
            Assert.That(store.CountPlays(sharedHash), Is.EqualTo(7L));
            Assert.That(store.CountPlays(GameMode.Typing, null), Is.EqualTo(2L));
            Assert.That(store.CountPlays(GameMode.Vsrg, null), Is.EqualTo(5L));
            Assert.That(store.CountPlays(GameMode.Vsrg, 4), Is.EqualTo(3L));
            Assert.That(store.CountPlays(null, 7), Is.EqualTo(1L));
            Assert.That(store.CountPlays(null, null), Is.EqualTo(7L));

            using var conn = db.CreateConnection();
            string plan = ExplainPlan(conn,
                "SELECT id FROM plays WHERE chart_hash = $h AND ruleset = $r AND key_count = $k ORDER BY score DESC LIMIT 10;",
                ("$h", sharedHash), ("$r", (int)OrtrRuleset.VsrgContinuous), ("$k", 4));
            Assert.That(plan, Does.Contain("idx_plays_chart_ruleset_keys_score"));
        }

        [Test]
        public void RatingStoreIsolatesTypingAndVsrgKeyCountsWithoutCrossInvalidation()
        {
            const string sharedKey = "pack.ortm|chart.cbor";
            const string modelFp = "model-fp-typing";
            const string officialVer = "official-v1";

            var scope4k = new RatingScope(GameMode.Vsrg, 4, VsrgBaselineRatingCalculator.DefaultCalcId, VsrgBaselineRatingCalculator.DefaultCalcVersion);
            var scope7k = new RatingScope(GameMode.Vsrg, 7, VsrgBaselineRatingCalculator.DefaultCalcId, VsrgBaselineRatingCalculator.DefaultCalcVersion);
            var scope8k = new RatingScope(GameMode.Vsrg, 8, VsrgBaselineRatingCalculator.DefaultCalcId, VsrgBaselineRatingCalculator.DefaultCalcVersion);

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);

            store.SaveChanges(new Dictionary<string, ChartRatings> { [sharedKey] = MakeRatings(22.0, 5.5) }, Array.Empty<string>(), modelFp, officialVer);
            store.SaveChanges(scope4k, new Dictionary<string, ChartRatings> { [sharedKey] = MakeRatings(9.2, 9.2) }, Array.Empty<string>());
            store.SaveChanges(scope7k, new Dictionary<string, ChartRatings> { [sharedKey] = MakeRatings(13.4, 13.4) }, Array.Empty<string>());
            store.SaveChanges(scope8k, new Dictionary<string, ChartRatings> { [sharedKey] = MakeRatings(15.8, 15.8) }, Array.Empty<string>());

            Assert.That(store.LoadValid(modelFp, officialVer, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(22.0).Within(1e-9));
            Assert.That(store.LoadValid(scope4k, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(9.2).Within(1e-9));
            Assert.That(store.LoadValid(scope7k, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(13.4).Within(1e-9));
            Assert.That(store.LoadValid(scope8k, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(15.8).Within(1e-9));

            // Deleting 4K must leave Typing, 7K, and 8K untouched.
            store.SaveChanges(scope4k, new Dictionary<string, ChartRatings>(), new[] { sharedKey });
            Assert.That(store.LoadValid(scope4k, RatingCache.Rates), Is.Empty);
            Assert.That(store.LoadValid(modelFp, officialVer, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(22.0).Within(1e-9));
            Assert.That(store.LoadValid(scope7k, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(13.4).Within(1e-9));
            Assert.That(store.LoadValid(scope8k, RatingCache.Rates)[sharedKey].RatingAt(1.0)!.Rr, Is.EqualTo(15.8).Within(1e-9));

            // Bumping calc_version invalidates VSRG queries for v2 while keeping Typing valid.
            var scope7kV2 = scope7k with { CalcVersion = "next" };
            Assert.That(store.LoadValid(scope7kV2, RatingCache.Rates), Is.Empty);
            Assert.That(store.LoadValid(modelFp, officialVer, RatingCache.Rates), Contains.Key(sharedKey));

            // Changing Typing model fingerprint invalidates Typing without affecting VSRG.
            Assert.That(store.LoadValid("model-fp-v2", officialVer, RatingCache.Rates), Is.Empty);
            Assert.That(store.LoadValid(scope7k, RatingCache.Rates), Contains.Key(sharedKey));
        }

        [Test]
        public void RatingCacheAndShownRatingsComputePersistAndReloadVsrgBaselineRatings()
        {
            string archivePath = Path.Combine(root, "vsrg-song.ortm");
            File.WriteAllText(archivePath, "dummy-vsrg-archive");
            var set = new BeatmapSet { SetKey = "vsrg-song", ArchivePath = archivePath, FolderPath = root };
            var diff = MakeVsrgDifficulty(set, "4K Stream", keyCount: 4, scratchMask: 0UL, noteTimesMs: Enumerable.Range(0, 40).Select(i => i * 125.0).ToArray());
            set.Difficulties.Add(diff);

            double expected1x = MultiKeyRatingCalculator.Instance.Calculate(diff, 1.0).Overall;
            double expected15x = MultiKeyRatingCalculator.Instance.Calculate(diff, 1.5).Overall;

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new RatingStore(db);
                using var cache = new RatingCache(store, workers: 1, persist: true);
                var shown = new ShownRatings(cache) { Rate = 1.0, Official = true };

                Assert.That(shown.Of(diff), Is.EqualTo(ShownRating.Pending(RatingKind.Vsrg)));

                cache.RateNow(diff);
                cache.Save();

                var shown1x = shown.Of(diff);
                Assert.That(shown1x.Kind, Is.EqualTo(RatingKind.Vsrg));
                Assert.That(shown1x.State, Is.EqualTo(ShownState.Rated));
                Assert.That(shown1x.Value, Is.EqualTo(expected1x).Within(1e-9));

                shown.Rate = 1.5;
                Assert.That(shown.Of(diff).Value, Is.EqualTo(expected15x).Within(1e-9));

                using var conn = db.CreateConnection();
                Assert.That(
                    ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE mode = 1 AND key_count = 4 AND calc_id = 'vsrg-multikey' AND calc_version = '3';"),
                    Is.EqualTo(RatingCache.Rates.Count));
            }

            // Reopen and verify the cached VSRG rating loads from SQLite without invoking the rater.
            int raterCalls = 0;
            using var reopened = OpenRtDatabase.Open(root);
            using var reloadedCache = new RatingCache(
                new RatingStore(reopened),
                workers: 1,
                persist: false,
                rater: d => { Interlocked.Increment(ref raterCalls); return RatingCache.Rate(d); });
            reloadedCache.Start(new[] { set });
            Assert.That(raterCalls, Is.EqualTo(0));
            Assert.That(reloadedCache.RatingAt(diff, 1.0)!.Rr, Is.EqualTo(expected1x).Within(1e-9));
        }

        [Test]
        public void FilterQueryParserAndMatcherSupportModeKeysShorthandAndScratchOnUnloadedSummaries()
        {
            var library = BuildMixedUnloadedLibrary();

            Assert.That(MatchNames("mode=vsrg", library), Is.EquivalentTo(new[] { "4K Normal", "6K Hard", "7K Expert", "8K Insane", "5K+1 Club", "7K+1 Another" }));
            Assert.That(MatchNames("mode=typing", library), Is.EquivalentTo(new[] { "Typing Standard" }));
            Assert.That(MatchNames("mode!=typing", library), Has.Count.EqualTo(6));
            Assert.That(MatchNames("keys=4", library), Is.EqualTo(new[] { "4K Normal" }));
            Assert.That(MatchNames("key=7", library), Is.EqualTo(new[] { "7K Expert" }));
            Assert.That(MatchNames("k>=7 mode=vsrg", library), Is.EquivalentTo(new[] { "7K Expert", "8K Insane", "7K+1 Another" }));
            Assert.That(MatchNames("4k", library), Is.EqualTo(new[] { "4K Normal" }));
            Assert.That(MatchNames("6k", library), Is.EquivalentTo(new[] { "6K Hard", "5K+1 Club" }));
            Assert.That(MatchNames("7k", library), Is.EqualTo(new[] { "7K Expert" }));
            Assert.That(MatchNames("8k", library), Is.EquivalentTo(new[] { "8K Insane", "7K+1 Another" }));
            Assert.That(MatchNames("7k+1", library), Is.EqualTo(new[] { "7K+1 Another" }));
            Assert.That(MatchNames("5k+1", library), Is.EqualTo(new[] { "5K+1 Club" }));
            Assert.That(MatchNames("scratch", library), Is.EquivalentTo(new[] { "5K+1 Club", "7K+1 Another" }));
            Assert.That(MatchNames("mode=vsrg scratch=false", library), Is.EquivalentTo(new[] { "4K Normal", "6K Hard", "7K Expert", "8K Insane" }));
            Assert.That(MatchNames("mode=typing mode=vsrg", library), Is.Empty);

            // Quoted shorthand stays a free-text phrase and never triggers keymode filtering.
            var quotedCriteria = FilterQueryParser.Parse("\"4k\"");
            Assert.That(quotedCriteria.ModeFilter, Is.Null);
            Assert.That(quotedCriteria.Numeric, Is.Empty);
            Assert.That(quotedCriteria.SearchTerms.Single().SearchTerm, Is.EqualTo("4k"));

            // Matching works directly on unloaded DifficultySummary without loading notes.
            var summary = new DifficultySummary
            {
                Name = "7K+1 Another",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL,
                StarRating = 6.5
            };
            var meta = new BeatmapMeta { SongName = "Turntable", Bpm = 150.0 };
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("7k+1"), meta, summary), Is.True);
            Assert.That(FilterMatcher.Matches(FilterQueryParser.Parse("4k"), meta, summary), Is.False);
            Assert.That(library.SelectMany(s => s.Difficulties).All(d => !d.IsLoaded && d.Notes.Count == 0), Is.True);
        }

        [Test]
        public void ChartSearchAppliesActiveKeymodeBeforeRatingSortSoTypingAndVsrgNeverMix()
        {
            var typingLow = MakeUnloadedSet("Typing Low", GameMode.Typing, 41, 0UL, rating: 5.0);
            var typingHigh = MakeUnloadedSet("Typing High", GameMode.Typing, 41, 0UL, rating: 30.0);
            var vsrgLow = MakeUnloadedSet("VSRG 4K Low", GameMode.Vsrg, 4, 0UL, rating: 8.0);
            var vsrgHigh = MakeUnloadedSet("VSRG 4K High", GameMode.Vsrg, 4, 0UL, rating: 19.0);
            var vsrg7k = MakeUnloadedSet("VSRG 7K Mid", GameMode.Vsrg, 7, 0UL, rating: 12.0);
            var library = new[] { typingHigh, vsrgHigh, typingLow, vsrg7k, vsrgLow };
            var context = new SearchContext { RatingOf = d => d.StarRating };

            var vsrg4kOnly = ChartSearch.Run("", SortMode.Rating, library, context, activeKeymode: KeymodeKey.Vsrg(4));
            Assert.That(vsrg4kOnly.Select(r => r.Set.Meta.SongName), Is.EqualTo(new[] { "VSRG 4K Low", "VSRG 4K High" }));

            var typingCriteria = FilterQueryParser.Parse("");
            typingCriteria.ActiveKeymode = KeymodeKey.Typing;
            var typingOnly = ChartSearch.Run(typingCriteria, SortMode.Rating, library, context);
            Assert.That(typingOnly.Select(r => r.Set.Meta.SongName), Is.EqualTo(new[] { "Typing Low", "Typing High" }));

            // Even without ActiveKeymode, Rating sort keeps Typing and VSRG partitioned rather than interleaving 5.0, 8.0, 12.0, 19.0, 30.0.
            var mixedSorted = ChartSearch.Run("", SortMode.Rating, library, context);
            Assert.That(
                mixedSorted.Select(r => r.Set.Meta.SongName),
                Is.EqualTo(new[] { "Typing Low", "Typing High", "VSRG 4K Low", "VSRG 7K Mid", "VSRG 4K High" }));
        }

        [Test]
        public void VsrgBaselineCalculatorIsDeterministicZeroNoteSafeExcludesMinesFromNpsAndIsRateMonotonic()
        {
            var calc = VsrgBaselineRatingCalculator.Instance;
            Assert.That(calc.CalcId, Is.EqualTo("vsrg-baseline"));
            Assert.That(calc.CalcVersion, Is.EqualTo("3"));
            Assert.That(calc.Supports(GameMode.Vsrg, 4), Is.True);
            Assert.That(calc.Supports(GameMode.Vsrg, 18), Is.True);
            Assert.That(calc.Supports(GameMode.Typing, 41), Is.False);
            Assert.That(calc.Supports(GameMode.Vsrg, 0), Is.False);
            Assert.That(RatingCalculatorRegistry.Default.Resolve(GameMode.Vsrg, 7), Is.SameAs(MultiKeyRatingCalculator.Instance));
            Assert.That(RatingCalculatorRegistry.Default.GetById("vsrg-baseline"), Is.SameAs(calc));
            Assert.That(RatingCalculatorRegistry.Default.Resolve(GameMode.Typing, 41), Is.Null);

            // Zero-note and mines-only safety.
            var empty = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4 };
            Assert.That(calc.Calculate(empty, 1.0), Is.EqualTo(ChartRatingResult.Zero));

            var minesOnly = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, Time = TimeSpan.FromMilliseconds(500), TypeString = "mine" },
                    new() { Column = 1, Time = TimeSpan.FromMilliseconds(1000), TypeString = "mine" }
                }
            };
            var minesOnlyResult = calc.Calculate(minesOnly, 1.0);
            Assert.That(minesOnlyResult.Overall, Is.EqualTo(0.0));
            Assert.That(minesOnlyResult.AverageNps, Is.EqualTo(0.0));
            Assert.That(minesOnlyResult.PeakNps, Is.EqualTo(0.0));
            Assert.That(minesOnlyResult.MineRatio, Is.EqualTo(1.0));

            // Invalid rates rejected deterministically.
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.Calculate(empty, 0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.Calculate(empty, -1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.Calculate(empty, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => calc.Calculate(empty, double.PositiveInfinity));

            // Build a 4K chart with taps, holds, and chords, then compare with a shuffled copy and a mine-augmented copy.
            var baseNotes = new List<HitNote>();
            for (int i = 0; i < 40; i++)
            {
                double t = i * 100.0;
                baseNotes.Add(new HitNote { Column = (byte)(i % 4), Time = TimeSpan.FromMilliseconds(t), TypeString = i % 4 == 0 ? "hold" : "tap", Duration = i % 4 == 0 ? TimeSpan.FromMilliseconds(150) : null });
                if (i % 5 == 0)
                    baseNotes.Add(new HitNote { Column = (byte)((i + 1) % 4), Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
            }

            var chartA = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = baseNotes };
            var shuffledNotes = baseNotes.Reverse<HitNote>().ToList();
            var chartShuffled = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = shuffledNotes };

            var firstRun = calc.Calculate(chartA, 1.0);
            var secondRun = calc.Calculate(chartA, 1.0);
            var shuffledRun = calc.Calculate(chartShuffled, 1.0);
            Assert.That(secondRun, Is.EqualTo(firstRun));
            Assert.That(shuffledRun, Is.EqualTo(firstRun));
            Assert.That(firstRun.HoldRatio, Is.GreaterThan(0.0).And.LessThan(1.0));
            Assert.That(firstRun.ChordRatio, Is.GreaterThan(0.0).And.LessThan(1.0));
            Assert.That(firstRun.MineRatio, Is.EqualTo(0.0));

            // Adding mines must not change AverageNps, PeakNps, HoldRatio, or ChordRatio.
            var withMinesNotes = new List<HitNote>(baseNotes);
            for (int m = 0; m < 25; m++)
                withMinesNotes.Add(new HitNote { Column = (byte)(m % 4), Time = TimeSpan.FromMilliseconds(500 + m * 20), TypeString = "mine" });
            var withMinesChart = new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = withMinesNotes };
            var withMinesResult = calc.Calculate(withMinesChart, 1.0);

            Assert.That(withMinesResult.AverageNps, Is.EqualTo(firstRun.AverageNps).Within(1e-12));
            Assert.That(withMinesResult.PeakNps, Is.EqualTo(firstRun.PeakNps).Within(1e-12));
            Assert.That(withMinesResult.HoldRatio, Is.EqualTo(firstRun.HoldRatio).Within(1e-12));
            Assert.That(withMinesResult.ChordRatio, Is.EqualTo(firstRun.ChordRatio).Within(1e-12));
            Assert.That(withMinesResult.MineRatio, Is.EqualTo(25.0 / withMinesNotes.Count).Within(1e-12));

            // Rate monotonicity across ascending playback rates.
            double[] rates = { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0 };
            ChartRatingResult previous = calc.Calculate(chartA, rates[0]);
            for (int r = 1; r < rates.Length; r++)
            {
                ChartRatingResult current = calc.Calculate(chartA, rates[r]);
                Assert.That(current.Overall, Is.GreaterThan(previous.Overall), $"rate {rates[r]} must exceed {rates[r - 1]}");
                Assert.That(current.AverageNps, Is.GreaterThan(previous.AverageNps));
                Assert.That(current.PeakNps, Is.GreaterThanOrEqualTo(previous.PeakNps));
                previous = current;
            }
        }

        [Test]
        public void RatingCacheExternalFolderStampInvalidatesOnSupportedChartEdit()
        {
            string extDir = Path.Combine(root, "ext-folder-set");
            Directory.CreateDirectory(extDir);
            string chartFile = Path.Combine(extDir, "track.sm");
            File.WriteAllText(chartFile, "#TITLE:Test;\n");

            var set = new BeatmapSet
            {
                SetKey = "ext-folder-set",
                FolderPath = extDir,
                ArchivePath = null,
                SourceKind = RtmParser.ExternalFolderSourceKind
            };
            var diff = MakeVsrgDifficulty(set, "4K Easy", keyCount: 4, scratchMask: 0UL, noteTimesMs: new[] { 0.0, 250.0, 500.0, 750.0, 1000.0 });
            set.Difficulties.Add(diff);

            int calls = 0;
            using var db = OpenRtDatabase.Open(root);
            using var cache = new RatingCache(
                new RatingStore(db),
                workers: 1,
                persist: true,
                rater: d =>
                {
                    Interlocked.Increment(ref calls);
                    return RatingCache.Rate(d);
                });

            cache.Start(new[] { set });
            WaitUntilCacheIdle(cache);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(cache.TryGet(diff, out var firstRatings), Is.True);
            Assert.That(firstRatings.Length, Is.GreaterThan(0L));
            Assert.That(firstRatings.WriteTicks, Is.GreaterThan(0L));

            // Unchanged external folder must not re-rate.
            cache.Start(new[] { set });
            WaitUntilCacheIdle(cache);
            Assert.That(calls, Is.EqualTo(1));

            // Modifying the supported chart file changes the stamp and invalidates the cached rating.
            DateTime prior = File.GetLastWriteTimeUtc(chartFile);
            File.WriteAllText(chartFile, "#TITLE:Test Updated;\n#ARTIST:Synth;\n");
            File.SetLastWriteTimeUtc(chartFile, prior.AddMinutes(1));

            cache.Start(new[] { set });
            WaitUntilCacheIdle(cache);
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(cache.TryGet(diff, out var updatedRatings), Is.True);
            Assert.That(updatedRatings.Length, Is.GreaterThan(firstRatings.Length));
        }

        [Test]
        public void RatingCacheScopeChangeDeletesOldScopeRowsWithoutOrphaning()
        {
            string archivePath = Path.Combine(root, "scope-change.ortm");
            File.WriteAllText(archivePath, "scope-v1");
            var set = new BeatmapSet { SetKey = "scope-change", ArchivePath = archivePath, FolderPath = root };
            var diff = MakeVsrgDifficulty(set, "Chart", keyCount: 7, scratchMask: 0UL, noteTimesMs: Enumerable.Range(0, 20).Select(i => i * 150.0).ToArray());
            set.Difficulties.Add(diff);

            double expected4k = MultiKeyRatingCalculator.Instance.Calculate(
                new BeatmapDifficulty { Mode = GameMode.Vsrg, KeyCount = 4, Notes = diff.Notes }, 1.0).Overall;

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new RatingStore(db);
                using var cache = new RatingCache(store, workers: 1, persist: true);
                cache.Start(new[] { set });
                WaitUntilCacheIdle(cache);
                cache.Save();

                using (var conn = db.CreateConnection())
                {
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE mode = 1 AND key_count = 7;"), Is.EqualTo(RatingCache.Rates.Count));
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE mode = 1 AND key_count = 4;"), Is.EqualTo(0L));
                }

                // Change the difficulty's keymode from 7K to 4K under the same rating_key and persist.
                diff.KeyCount = 4;
                cache.Start(new[] { set });
                WaitUntilCacheIdle(cache);
                cache.Save();

                using (var conn = db.CreateConnection())
                {
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE mode = 1 AND key_count = 7;"), Is.EqualTo(0L));
                    Assert.That(ScalarLong(conn, "SELECT COUNT(*) FROM chart_ratings WHERE mode = 1 AND key_count = 4;"), Is.EqualTo(RatingCache.Rates.Count));
                }
            }

            // Reopen and confirm the 4K rating loads cleanly with no orphaned 7K rows overwriting it.
            using var reopened = OpenRtDatabase.Open(root);
            using var reloaded = new RatingCache(new RatingStore(reopened), workers: 1, persist: false);
            Assert.That(reloaded.RatingAt(diff, 1.0)!.Rr, Is.EqualTo(expected4k).Within(1e-9));
        }

        [Test]
        public async System.Threading.Tasks.Task PlayEvaluatorPopulatesVsrgKeymodeFieldsOnPlayRecord()
        {
            byte[] chartHashBytes = Enumerable.Repeat((byte)0xAB, 32).ToArray();
            string chartHash = Convert.ToHexString(chartHashBytes).ToLowerInvariant();
            var replay = new OrtrReplay
            {
                ChartHash = chartHashBytes,
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                RulesVersion = 1,
                KeyCount = 8,
                ScratchMask = 1UL,
                PlayedAtUnixSeconds = 1_780_000_000UL,
                Results = new OrtrResults
                {
                    Score = 965_000UL,
                    Accuracy = 9_825_000UL,
                    MaxCombo = 320UL,
                    Counts = new ulong[] { 250, 50, 15, 5, 0, 2 }
                }
            };

            PlayRecord record = PlayEvaluator.Evaluate(replay, "Replays/2026-06/vsrg-run.ortr", "sha256-test", 512L, 100L);
            Assert.That(record.Mode, Is.EqualTo(GameMode.Vsrg));
            Assert.That(record.KeyCount, Is.EqualTo(8));
            Assert.That(record.ScratchMask, Is.EqualTo(1UL));

            using var db = OpenRtDatabase.Open(root);
            var store = new PlayStore(db);
            await store.UpsertAsync(record);

            var best = store.GetBestPlayForChart(chartHash, (int)OrtrRuleset.VsrgContinuous, keyCount: 8, mode: GameMode.Vsrg, scratchMask: 1UL);
            Assert.That(best, Is.Not.Null);
            Assert.That(best!.ReplayPath, Is.EqualTo("Replays/2026-06/vsrg-run.ortr"));
            Assert.That(store.CountPlays(GameMode.Vsrg, 8), Is.EqualTo(1L));
            Assert.That(store.CountPlays(GameMode.Typing, 41), Is.EqualTo(0L));
        }

        [Test]
        public void ChartSorterMixedModeSetMaxRatingIgnoresNonPrimaryModeDifficulties()
        {
            var mixedSet = new BeatmapSet { SetKey = "mixed", Meta = new BeatmapMeta { SongName = "Mixed Set" } };
            mixedSet.Difficulties.Add(new BeatmapDifficulty { ParentSet = mixedSet, DiffId = "m-t", Name = "Typing 5", Mode = GameMode.Typing, KeyCount = 41, StarRating = 5.0 });
            mixedSet.Difficulties.Add(new BeatmapDifficulty { ParentSet = mixedSet, DiffId = "m-v", Name = "4K 99", Mode = GameMode.Vsrg, KeyCount = 4, StarRating = 99.0 });

            var pureTypingHigh = MakeUnloadedSet("Pure Typing 10", GameMode.Typing, 41, 0UL, rating: 10.0);
            var context = new SearchContext { RatingOf = d => d.StarRating };

            // Without an active mode filter, mixedSet's PrimaryMode is Typing (5.0), so VSRG's 99.0 must not push it after Pure Typing 10.
            var sorted = ChartSearch.Run("", SortMode.Rating, new[] { pureTypingHigh, mixedSet }, context);
            Assert.That(sorted.Select(r => r.Set.Meta.SongName), Is.EqualTo(new[] { "Mixed Set", "Pure Typing 10" }));
        }

        private static void WaitUntilCacheIdle(RatingCache cache)
        {
            HangGuard.Until(() => !cache.Busy, "RatingCache to become idle");
        }

        private static void SeedAuthenticV2Database(string dbPath)
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ConnectionString;
            using var conn = new SqliteConnection(cs);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE map_sets (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    set_key TEXT NOT NULL, source_path TEXT NOT NULL UNIQUE, source_kind INTEGER NOT NULL DEFAULT 0,
                    is_archive INTEGER NOT NULL, file_length INTEGER NOT NULL, write_ticks INTEGER NOT NULL,
                    converted_ortm_path TEXT, converted_length INTEGER, converted_write_ticks INTEGER,
                    mapset_id TEXT NOT NULL DEFAULT '', song_name TEXT NOT NULL DEFAULT '',
                    title_romanized TEXT NOT NULL DEFAULT '', artist_name TEXT NOT NULL DEFAULT '',
                    artist_romanized TEXT NOT NULL DEFAULT '', mapper TEXT NOT NULL DEFAULT '',
                    source TEXT NOT NULL DEFAULT '', description TEXT NOT NULL DEFAULT '',
                    tags TEXT NOT NULL DEFAULT '', language TEXT NOT NULL DEFAULT '',
                    is_explicit INTEGER NOT NULL DEFAULT 0, bpm REAL NOT NULL DEFAULT 120.0,
                    offset_ticks INTEGER NOT NULL DEFAULT 0, preview_time_ticks INTEGER NOT NULL DEFAULT 0,
                    audio_file TEXT NOT NULL DEFAULT '', video_file TEXT, video_start_ticks INTEGER,
                    has_custom_hitsounds INTEGER NOT NULL DEFAULT 0, has_storyboard INTEGER NOT NULL DEFAULT 0,
                    audio_entry_name TEXT, background_entry_name TEXT,
                    background_files_json TEXT NOT NULL DEFAULT '[]', timing_points_json TEXT NOT NULL DEFAULT '[]',
                    date_added_ticks INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE charts (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    map_set_id INTEGER NOT NULL REFERENCES map_sets(id) ON DELETE CASCADE,
                    chart_hash TEXT NOT NULL DEFAULT '', sort_order INTEGER NOT NULL DEFAULT 0,
                    diff_id TEXT NOT NULL DEFAULT '', entry_name TEXT NOT NULL DEFAULT '',
                    name TEXT NOT NULL DEFAULT '', overall_difficulty REAL NOT NULL,
                    star_rating REAL NOT NULL DEFAULT 1.0, star_rating_nc REAL, star_rating_ht REAL,
                    bg_file TEXT, background_entry_name TEXT,
                    custom_keys_enabled INTEGER NOT NULL DEFAULT 0, number_row_enabled INTEGER NOT NULL DEFAULT 0,
                    spacebar_enabled INTEGER NOT NULL DEFAULT 0, note_count INTEGER NOT NULL DEFAULT 0,
                    tap_count INTEGER NOT NULL DEFAULT 0, hold_count INTEGER NOT NULL DEFAULT 0,
                    catch_count INTEGER NOT NULL DEFAULT 0, typing_section_count INTEGER NOT NULL DEFAULT 0,
                    length_ticks INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE chart_ratings (
                    rating_key TEXT NOT NULL, chart_hash TEXT NOT NULL DEFAULT '', rate REAL NOT NULL,
                    file_length INTEGER NOT NULL DEFAULT 0, write_ticks INTEGER NOT NULL DEFAULT 0,
                    model_fingerprint TEXT NOT NULL, official_version TEXT NOT NULL,
                    rr REAL, rr_status INTEGER NOT NULL, sr REAL,
                    failed INTEGER NOT NULL DEFAULT 0, updated_utc TEXT NOT NULL,
                    PRIMARY KEY (rating_key, rate)
                );
                CREATE INDEX idx_chart_ratings_hash ON chart_ratings(chart_hash, rate);
                CREATE TABLE plays (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    replay_path TEXT NOT NULL UNIQUE, replay_sha256 TEXT NOT NULL DEFAULT '',
                    file_length INTEGER NOT NULL DEFAULT 0, write_ticks INTEGER NOT NULL DEFAULT 0,
                    chart_hash TEXT NOT NULL, online_map_id TEXT, online_chart_id TEXT, chart_name TEXT, player TEXT,
                    played_at_utc TEXT NOT NULL, game_version TEXT NOT NULL DEFAULT '',
                    origin INTEGER NOT NULL DEFAULT 0, ruleset INTEGER NOT NULL DEFAULT 0, rules_version INTEGER NOT NULL DEFAULT 1,
                    score INTEGER NOT NULL, accuracy REAL NOT NULL, accuracy_e5 INTEGER NOT NULL DEFAULT 0,
                    max_combo INTEGER NOT NULL, grade TEXT NOT NULL,
                    marvelous INTEGER NOT NULL, perfect INTEGER NOT NULL, great INTEGER NOT NULL,
                    good INTEGER NOT NULL, bad INTEGER NOT NULL, miss INTEGER NOT NULL,
                    judge_level INTEGER, overall_difficulty REAL NOT NULL, od_override REAL,
                    playback_rate REAL NOT NULL DEFAULT 1.0, rate_permille INTEGER NOT NULL DEFAULT 1000,
                    mods TEXT NOT NULL DEFAULT '', audio_offset_ms INTEGER NOT NULL DEFAULT 0,
                    visual_offset_ms INTEGER NOT NULL DEFAULT 0, release_offset_ms INTEGER NOT NULL DEFAULT 0,
                    storyboard_visuals INTEGER, rhythm_score REAL, pp REAL, mean_error_ms REAL, unstable_rate REAL,
                    j4_score INTEGER NOT NULL DEFAULT 0, j4_accuracy REAL NOT NULL, j4_accuracy_e5 INTEGER NOT NULL DEFAULT 0,
                    j4_grade TEXT NOT NULL DEFAULT '', j4_marvelous INTEGER NOT NULL, j4_perfect INTEGER NOT NULL,
                    j4_great INTEGER NOT NULL, j4_good INTEGER NOT NULL, j4_bad INTEGER NOT NULL, j4_miss INTEGER NOT NULL
                );
                INSERT INTO map_sets (set_key, source_path, source_kind, is_archive, file_length, write_ticks, song_name)
                VALUES ('legacy-set', '/songs/legacy-typing.ortm', 1, 1, 2048, 100, 'Legacy Typing');
                INSERT INTO charts (map_set_id, chart_hash, diff_id, entry_name, name, overall_difficulty, note_count)
                VALUES (1, 'hash-typing-1', 'd1', 'insane.cbor', 'Insane', 7.5, 500);
                INSERT INTO chart_ratings VALUES ('legacy.ortm|insane.cbor', 'hash-typing-1', 0.75, 2048, 100, 'fp-v2', 'off-v2', 18.0, 0, 4.1, 0, '2026-01-01T00:00:00Z');
                INSERT INTO chart_ratings VALUES ('legacy.ortm|insane.cbor', 'hash-typing-1', 1.0, 2048, 100, 'fp-v2', 'off-v2', 24.5, 0, 5.4, 0, '2026-01-01T00:00:00Z');
                INSERT INTO chart_ratings VALUES ('legacy.ortm|insane.cbor', 'hash-typing-1', 1.5, 2048, 100, 'fp-v2', 'off-v2', 32.0, 0, 7.2, 0, '2026-01-01T00:00:00Z');
                INSERT INTO chart_ratings VALUES ('broken.ortm|bad.cbor', '', 0.0, 512, 50, 'fp-v2', 'off-v2', NULL, 2, NULL, 1, '2026-01-01T00:00:00Z');
                INSERT INTO plays (
                    replay_path, chart_hash, played_at_utc, score, accuracy, accuracy_e5, max_combo, grade,
                    marvelous, perfect, great, good, bad, miss, overall_difficulty,
                    j4_score, j4_accuracy, j4_accuracy_e5, j4_grade,
                    j4_marvelous, j4_perfect, j4_great, j4_good, j4_bad, j4_miss
                ) VALUES (
                    'Replays/2026-01/legacy.ortr', 'hash-typing-1', '2026-01-01T00:00:00Z', 985000, 99.2, 9920000, 500, 'S',
                    450, 45, 5, 0, 0, 0, 7.5, 985000, 99.2, 9920000, 'S', 450, 45, 5, 0, 0, 0
                );
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }

        private static PlayRecord MakePlay(string path, string chartHash, GameMode mode, int keyCount, ulong scratchMask, int ruleset, long score, double acc) => new()
        {
            ReplayPath = path,
            ChartHash = chartHash,
            Mode = mode,
            KeyCount = keyCount,
            ScratchMask = scratchMask,
            Ruleset = ruleset,
            PlayedAtUtc = "2026-06-01T12:00:00Z",
            Score = score,
            Accuracy = acc,
            AccuracyE5 = (long)Math.Round(acc * 100_000.0),
            MaxCombo = 400,
            Grade = "S",
            OverallDifficulty = 7.0,
            R7Score = mode == GameMode.Typing ? score : 0,
            R7Accuracy = mode == GameMode.Typing ? acc : 0.0,
            R7AccuracyE5 = mode == GameMode.Typing ? (long)Math.Round(acc * 100_000.0) : 0,
            R7Grade = mode == GameMode.Typing ? "S" : ""
        };

        private static ChartRatings MakeRatings(double rrBase, double srBase) => new()
        {
            Length = 2048,
            WriteTicks = 123456,
            At = RatingCache.Rates.Select(r => new RateRating
            {
                Rate = r,
                Rr = rrBase * r,
                RrStatus = RatingStatus.Rated,
                Sr = srBase * r
            }).ToList()
        };

        private static BeatmapDifficulty MakeVsrgDifficulty(BeatmapSet set, string name, int keyCount, ulong scratchMask, double[] noteTimesMs)
        {
            var diff = new BeatmapDifficulty
            {
                ParentSet = set,
                EntryName = name.Replace(' ', '-').ToLowerInvariant() + ".cbor",
                DiffId = name,
                Name = name,
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                IsLoaded = true
            };
            for (int i = 0; i < noteTimesMs.Length; i++)
                diff.Notes.Add(new HitNote { Column = (byte)(i % keyCount), Time = TimeSpan.FromMilliseconds(noteTimesMs[i]), TypeString = "tap" });
            diff.Summarize();
            return diff;
        }

        private static List<BeatmapSet> BuildMixedUnloadedLibrary() => new()
        {
            MakeUnloadedSet("Typing Standard", GameMode.Typing, 41, 0UL, 4.0),
            MakeUnloadedSet("4K Normal", GameMode.Vsrg, 4, 0UL, 3.0),
            MakeUnloadedSet("6K Hard", GameMode.Vsrg, 6, 0UL, 5.0),
            MakeUnloadedSet("7K Expert", GameMode.Vsrg, 7, 0UL, 6.0),
            MakeUnloadedSet("8K Insane", GameMode.Vsrg, 8, 0UL, 7.0, twoHalves: true),
            MakeUnloadedSet("5K+1 Club", GameMode.Vsrg, 6, 1UL, 5.5),
            MakeUnloadedSet("7K+1 Another", GameMode.Vsrg, 8, 1UL, 7.5)
        };

        private static BeatmapSet MakeUnloadedSet(string name, GameMode mode, int keyCount, ulong scratchMask, double rating,
            bool twoHalves = false)
        {
            var set = new BeatmapSet { SetKey = name, Meta = new BeatmapMeta { SongName = name, ArtistName = "Artist", Mapper = "Mapper", Bpm = 160 } };
            set.Difficulties.Add(new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = name,
                Name = name,
                Mode = mode,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                TwoHalves = twoHalves,
                StarRating = rating,
                IsLoaded = false
            });
            return set;
        }

        private static List<string> MatchNames(string query, IEnumerable<BeatmapSet> library) =>
            ChartSearch.Run(query, SortMode.Title, library).SelectMany(r => r.Difficulties).Select(d => d.Name).ToList();

        private static long ScalarLong(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        private static List<string> ReadColumns(SqliteConnection conn, string table)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info({table});";
            using var reader = cmd.ExecuteReader();
            var cols = new List<string>();
            while (reader.Read()) cols.Add(reader.GetString(1));
            return cols;
        }

        private static List<string> ReadStrings(SqliteConnection conn, string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            using var reader = cmd.ExecuteReader();
            var values = new List<string>();
            while (reader.Read()) values.Add(reader.GetString(0));
            return values;
        }

        private static string ExplainPlan(SqliteConnection conn, string sql, params (string Name, object Value)[] parameters)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "EXPLAIN QUERY PLAN " + sql;
            foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
            using var reader = cmd.ExecuteReader();
            var lines = new List<string>();
            while (reader.Read()) lines.Add(reader.GetString(3));
            return string.Join("\n", lines);
        }
    }
}
