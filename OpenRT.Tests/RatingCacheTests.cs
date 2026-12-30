using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Rating.Official;

namespace OpenRT.Tests
{
    /// <summary>The background rating cache: queueing, priority, the cache file and what a bad chart does.</summary>
    [TestFixture]
    public class RatingCacheTests
    {
        private string folder = "";

        [SetUp]
        public void CreateFolder()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-rating-cache-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private string CachePath => Path.Combine(folder, "Cache", "ratings.json");

        private static BeatmapSet SetOf(string name, int difficulties, string? archive = null)
        {
            var set = new BeatmapSet { SetKey = name, FolderPath = "charts/" + name, ArchivePath = archive };
            for (int i = 0; i < difficulties; i++)
            {
                set.Difficulties.Add(new BeatmapDifficulty { DiffId = $"{name}-{i}", Name = $"{name} {i}", EntryName = $"{name}{i}.json", ParentSet = set });
            }
            return set;
        }

        // A rating that depends on the chart so a mix-up between charts shows.
        private static ChartRatings RatingsFor(BeatmapDifficulty difficulty)
        {
            double seed = difficulty.Name.Length + difficulty.Name[^1] / 10.0;
            var ratings = new ChartRatings();
            foreach (double rate in RatingCache.Rates)
                ratings.At.Add(new RateRating { Rate = rate, Rr = seed * rate, Sr = seed / 2 * rate });
            return ratings;
        }

        private static void WaitUntilIdle(RatingCache cache)
        {
            HangGuard.Until(() => !cache.Busy, "the cache to finish rating");
        }

        [Test]
        public void StartRatesEveryDifficultyAndLooksUpValuesByRate()
        {
            var sets = new[] { SetOf("a", 3), SetOf("b", 2) };
            using var cache = new RatingCache(CachePath, workers: 2, persist: false, rater: RatingsFor);

            cache.Start(sets);
            WaitUntilIdle(cache);

            Assert.That(cache.Computed, Is.EqualTo(5));
            var chart = sets[0].Difficulties[1];
            double seed = RatingsFor(chart).At[0].Rr!.Value / RatingCache.Rates[0];
            Assert.That(cache.RatingAt(chart, 0.75)!.Rr, Is.EqualTo(seed * 0.75).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.0)!.Rr, Is.EqualTo(seed).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.5)!.Rr, Is.EqualTo(seed * 1.5).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.0 + 1e-9), Is.Not.Null, "a rate within the tolerance is the same rate");
            Assert.That(cache.RatingAt(chart, 1.2), Is.Null, "a rate that was not rated has no value, and none is interpolated");
        }

        [Test]
        public void ARateListLongerThanTodaysIsLookedUpTheSameWay()
        {
            var ratings = new ChartRatings();
            for (double rate = 0.5; rate <= 2.0 + 1e-9; rate += 0.05)
                ratings.At.Add(new RateRating { Rate = Math.Round(rate, 2), Rr = rate * 10 });

            Assert.That(ratings.RatingAt(0.5)!.Rr, Is.EqualTo(5).Within(1e-9));
            Assert.That(ratings.RatingAt(1.35)!.Rr, Is.EqualTo(13.5).Within(1e-9));
            Assert.That(ratings.RatingAt(2.0)!.Rr, Is.EqualTo(20).Within(1e-9));
            Assert.That(ratings.RatingAt(2.05), Is.Null);
        }

        [Test]
        public void PrioritizedDifficultiesAreRatedBeforeTheQueue()
        {
            var sets = new[] { SetOf("a", 6) };
            var order = new List<string>();
            using var firstStarted = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                lock (order) order.Add(difficulty.Name);
                if (order.Count == 1)
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                }
                return RatingsFor(difficulty);
            }
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: Rater);

            cache.Start(sets);
            HangGuard.Wait(firstStarted, "the first rating to start");
            cache.Prioritize(new[] { sets[0].Difficulties[5], sets[0].Difficulties[4] });
            release.Set();
            WaitUntilIdle(cache);

            Assert.That(order.Take(3), Is.EqualTo(new[] { "a 0", "a 5", "a 4" }));
            Assert.That(order, Has.Count.EqualTo(6), "every difficulty is rated once");
        }

        [Test]
        public void PrioritizeKeepsOnlyTheLatestViewAndABoundedNumber()
        {
            var set = SetOf("a", RatingCache.MaxUrgent + 40);
            var seen = new List<string>();
            using var firstStarted = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                lock (seen) seen.Add(difficulty.Name);
                if (seen.Count == 1)
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                }
                return RatingsFor(difficulty);
            }
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: Rater);
            cache.Start(new[] { set });
            HangGuard.Wait(firstStarted, "the first rating to start");

            cache.Prioritize(set.Difficulties.Skip(10).Take(5));
            cache.Prioritize(set.Difficulties.AsEnumerable().Reverse());
            release.Set();
            WaitUntilIdle(cache);

            Assert.That(seen[1], Is.EqualTo(set.Difficulties[^1].Name), "the later view replaces the earlier one");
            Assert.That(seen.Skip(1).Take(RatingCache.MaxUrgent).Select(n => set.Difficulties.FindIndex(d => d.Name == n)),
                Is.Ordered.Descending, "the nearest of at most MaxUrgent come first, in the order given");
        }

        [Test]
        public void ARatingThatThrowsLeavesAFailedSentinelAndTheRestIsRated()
        {
            var set = SetOf("a", 3);
            int calls = 0;
            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                Interlocked.Increment(ref calls);
                if (difficulty.Name == "a 1") throw new InvalidOperationException("broken chart");
                return RatingsFor(difficulty);
            }
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: Rater);

            cache.Start(new[] { set });
            WaitUntilIdle(cache);

            Assert.That(cache.TryGet(set.Difficulties[1], out var failed), Is.True);
            Assert.That(failed.Failed, Is.True);
            Assert.That(cache.RatingAt(set.Difficulties[1], 1.0), Is.Null);
            Assert.That(cache.RatingAt(set.Difficulties[0], 1.0), Is.Not.Null);
            Assert.That(cache.RatingAt(set.Difficulties[2], 1.0), Is.Not.Null);

            cache.Start(new[] { set });
            WaitUntilIdle(cache);
            Assert.That(calls, Is.EqualTo(3), "a failed chart is not tried again while its archive is unchanged");
        }

        [Test]
        public void RateNowRatesOnTheCallingThreadAndKeepsTheResult()
        {
            var set = SetOf("a", 1);
            int calls = 0;
            using var cache = new RatingCache(CachePath, persist: false, rater: d => { calls++; return RatingsFor(d); });

            var first = cache.RateNow(set.Difficulties[0]);
            var second = cache.RateNow(set.Difficulties[0]);

            Assert.That(second, Is.SameAs(first));
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(cache.RatingAt(set.Difficulties[0], 1.5), Is.Not.Null);
        }

        [Test]
        public void RatingsComeBackFromTheCacheFileWithoutRatingAgain()
        {
            var sets = new[] { SetOf("a", 2) };
            using (var cache = new RatingCache(CachePath, workers: 1, rater: RatingsFor))
            {
                cache.Start(sets);
                WaitUntilIdle(cache);
            }
            Assert.That(File.Exists(CachePath), Is.True);

            int calls = 0;
            using var reopened = new RatingCache(CachePath, workers: 1, rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });
            reopened.Start(sets);
            WaitUntilIdle(reopened);

            Assert.That(calls, Is.EqualTo(0));
            var expected = RatingsFor(sets[0].Difficulties[0]).At[2];
            var loaded = reopened.RatingAt(sets[0].Difficulties[0], 1.5)!;
            Assert.That(loaded.Rr, Is.EqualTo(expected.Rr), "full precision survives the file");
            Assert.That(loaded.Sr, Is.EqualTo(expected.Sr));
        }

        [Test]
        public void UnratedAndMissingValuesSurviveTheCacheFile()
        {
            var set = SetOf("a", 1);
            ChartRatings Rater(BeatmapDifficulty difficulty) => new()
            {
                At =
                {
                    new RateRating { Rate = 0.75, Rr = 12.5, Sr = 4.5 },
                    new RateRating { Rate = 1.0, Rr = null, RrStatus = RatingStatus.Unrated, Sr = 5.5 },
                    new RateRating { Rate = 1.5, Rr = null, RrStatus = RatingStatus.Failed, Sr = null }
                }
            };
            using (var cache = new RatingCache(CachePath, workers: 1, rater: Rater))
            {
                cache.Start(new[] { set });
                WaitUntilIdle(cache);
            }

            using var reopened = new RatingCache(CachePath, workers: 1, rater: _ => throw new AssertionException("rated again"));
            Assert.That(reopened.RatingAt(set.Difficulties[0], 0.75)!.RrStatus, Is.EqualTo(RatingStatus.Rated));
            Assert.That(reopened.RatingAt(set.Difficulties[0], 1.0)!.RrStatus, Is.EqualTo(RatingStatus.Unrated));
            Assert.That(reopened.RatingAt(set.Difficulties[0], 1.0)!.Sr, Is.EqualTo(5.5));
            Assert.That(reopened.RatingAt(set.Difficulties[0], 1.5)!.RrStatus, Is.EqualTo(RatingStatus.Failed));
            Assert.That(reopened.RatingAt(set.Difficulties[0], 1.5)!.Sr, Is.Null);
        }

        [Test]
        public void ACacheThatDoesNotPersistNeverWritesTheFile()
        {
            var sets = new[] { SetOf("a", 2) };
            using (var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor))
            {
                cache.Start(sets);
                WaitUntilIdle(cache);
                cache.Save();
            }

            Assert.That(File.Exists(CachePath), Is.False);
            Assert.That(Directory.Exists(Path.GetDirectoryName(CachePath)), Is.False);
        }

        [TestCase("version")]
        [TestCase("official")]
        [TestCase("model")]
        public void AChangedHeaderDiscardsTheWholeFile(string field)
        {
            var sets = new[] { SetOf("a", 2) };
            using (var cache = new RatingCache(CachePath, workers: 1, rater: RatingsFor))
            {
                cache.Start(sets);
                WaitUntilIdle(cache);
            }
            var file = JObject.Parse(File.ReadAllText(CachePath));
            file[field] = field == "version" ? 1 : "changed";
            File.WriteAllText(CachePath, file.ToString());

            int calls = 0;
            using var reopened = new RatingCache(CachePath, workers: 1, persist: false, rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });
            reopened.Start(sets);
            WaitUntilIdle(reopened);

            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void AChangedRateListDiscardsTheWholeFile()
        {
            var sets = new[] { SetOf("a", 1) };
            using (var cache = new RatingCache(CachePath, workers: 1, rater: RatingsFor))
            {
                cache.Start(sets);
                WaitUntilIdle(cache);
            }
            var file = JObject.Parse(File.ReadAllText(CachePath));
            ((JArray)file["rates"]!).Add(2.0);
            File.WriteAllText(CachePath, file.ToString());

            int calls = 0;
            using var reopened = new RatingCache(CachePath, workers: 1, persist: false, rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });
            reopened.Start(sets);
            WaitUntilIdle(reopened);

            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void AnotherModelFileDiscardsTheFile()
        {
            var sets = new[] { SetOf("a", 1) };
            using (var cache = new RatingCache(CachePath, workers: 1, rater: RatingsFor))
            {
                cache.Start(sets);
                WaitUntilIdle(cache);
            }
            string otherModel = Path.Combine(folder, "other-model.json");
            File.WriteAllText(otherModel, "{\"another\":\"model\"}");

            int calls = 0;
            using var reopened = new RatingCache(CachePath, otherModel, workers: 1, persist: false, rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });
            reopened.Start(sets);
            WaitUntilIdle(reopened);

            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void AnUnreadableCacheFileIsRatedAgain()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            File.WriteAllText(CachePath, "{ this is not json");
            var set = SetOf("a", 1);
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor);

            cache.Start(new[] { set });
            WaitUntilIdle(cache);

            Assert.That(cache.RatingAt(set.Difficulties[0], 1.0), Is.Not.Null);
        }

        [Test]
        public void AChangedArchiveIsRatedAgainAndARemovedOneKeepsItsRating()
        {
            string archive = Path.Combine(folder, "a.rtm");
            File.WriteAllText(archive, "one");
            var kept = SetOf("a", 1, archive);
            var gone = SetOf("b", 1);
            int calls = 0;
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });
            cache.Start(new[] { kept, gone });
            WaitUntilIdle(cache);
            Assert.That(calls, Is.EqualTo(2));

            File.WriteAllText(archive, "a longer archive");
            cache.Start(new[] { kept });
            WaitUntilIdle(cache);

            Assert.That(calls, Is.EqualTo(3), "the archive changed");
            Assert.That(cache.TryGet(gone.Difficulties[0], out _), Is.True, "a song that is away keeps its rating");
        }

        [Test]
        public void AnEmptyLibraryLeavesTheCacheAlone()
        {
            var set = SetOf("a", 1);
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor);
            cache.Start(new[] { set });
            WaitUntilIdle(cache);

            cache.Start(Array.Empty<BeatmapSet>());

            Assert.That(cache.TryGet(set.Difficulties[0], out _), Is.True);
        }

        [Test]
        public void ARestartReplacesWhatWasWaitingAndNeverRatesAKeyTwice()
        {
            var first = SetOf("a", 8);
            var reloaded = SetOf("a", 8);
            var counts = new Dictionary<string, int>();
            using var firstStarted = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                int total;
                lock (counts) total = counts[difficulty.Name] = counts.GetValueOrDefault(difficulty.Name) + 1;
                if (total == 1 && difficulty.Name == "a 0")
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                }
                return RatingsFor(difficulty);
            }
            using var cache = new RatingCache(CachePath, workers: 2, persist: false, rater: Rater);

            cache.Start(new[] { first });
            HangGuard.Wait(firstStarted, "the first rating to start");
            cache.Start(new[] { reloaded });
            cache.Prioritize(reloaded.Difficulties.Take(3));
            release.Set();
            WaitUntilIdle(cache);

            Assert.That(counts.Values, Has.All.EqualTo(1));
            Assert.That(counts, Has.Count.EqualTo(8));
        }

        [Test]
        public void RatingAChartGivesOneEntryPerRateWithTheRhythmRatingOfThatRate()
        {
            var difficulty = StreamChart();
            var rated = RhythmRating.RateAt(difficulty.ParentSet!, difficulty, new[] { 1.0, 1.5, 0.75 });
            var (nm, dt, ht) = (rated[0], rated[1], rated[2]);

            var ratings = RatingCache.Rate(difficulty);

            Assert.That(ratings.Failed, Is.False);
            Assert.That(ratings.At.Select(a => a.Rate), Is.EqualTo(RatingCache.Rates));
            Assert.That(ratings.RatingAt(0.75)!.Rr, Is.EqualTo(ht.Rr));
            Assert.That(ratings.RatingAt(1.0)!.Rr, Is.EqualTo(nm.Rr));
            Assert.That(ratings.RatingAt(1.5)!.Rr, Is.EqualTo(dt.Rr));
            Assert.That(ratings.At.Select(a => a.RrStatus), Has.All.EqualTo(RatingStatus.Rated));
            Assert.That(ratings.At.Select(a => a.Sr), Has.All.Not.Null.And.All.GreaterThan(0.0));
            Assert.That(ratings.RatingAt(1.5)!.Sr!.Value, Is.GreaterThan(ratings.RatingAt(0.75)!.Sr!.Value), "faster is harder");
        }

        [Test]
        public void ARestartKeepsTheViewSentBeforeIt()
        {
            var set = SetOf("a", 6);
            var order = new List<string>();
            using var firstStarted = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                bool first;
                lock (order)
                {
                    order.Add(difficulty.Name);
                    first = order.Count == 1;
                }
                if (first)
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                }
                return RatingsFor(difficulty);
            }
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: Rater);

            cache.Prioritize(new[] { set.Difficulties[5], set.Difficulties[4], set.Difficulties[3] });
            HangGuard.Wait(firstStarted, "the worker to start on 'a 5'");
            cache.Start(new[] { set });
            release.Set();
            WaitUntilIdle(cache);

            Assert.That(order.Take(3), Is.EqualTo(new[] { "a 5", "a 4", "a 3" }), "the rows in view still go first after the library is applied");
            Assert.That(order, Has.Count.EqualTo(6).And.Unique);
        }

        [Test]
        public void APausedCacheRatesNothingNewAndResumingContinues()
        {
            var set = SetOf("a", 6);
            int calls = 0;
            using var firstStarted = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            ChartRatings Rater(BeatmapDifficulty difficulty)
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                }
                return RatingsFor(difficulty);
            }
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: Rater);
            cache.Start(new[] { set });
            HangGuard.Wait(firstStarted, "the first rating to start");
            cache.Pause();
            Assert.That(cache.IsPaused, Is.True);
            release.Set();

            // Workers finish the chart they are on, then wait.
            HangGuard.Until(() => cache.Computed >= 1, "the chart already being rated to finish");
            Thread.Sleep(150);
            int whilePaused = cache.Computed;
            Assert.That(whilePaused, Is.EqualTo(1), "only the chart that was already being rated finishes");
            Assert.That(cache.Busy, Is.True, "charts are still waiting");

            cache.Prioritize(new[] { set.Difficulties[5] });
            Thread.Sleep(100);
            Assert.That(cache.Computed, Is.EqualTo(whilePaused), "prioritizing while paused only reorders");

            cache.Resume();
            WaitUntilIdle(cache);

            Assert.That(cache.Computed, Is.EqualTo(6));
            Assert.That(calls, Is.EqualTo(6));
            Assert.That(cache.IsPaused, Is.False);
        }

        [Test]
        public void APausedCacheStartedAfterwardsParksNoWorkersUntilResumed()
        {
            var set = SetOf("a", 3);
            int calls = 0;
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: d => { Interlocked.Increment(ref calls); return RatingsFor(d); });
            cache.Pause();

            cache.Start(new[] { set });
            Thread.Sleep(150);
            Assert.That(calls, Is.EqualTo(0));

            cache.Resume();
            WaitUntilIdle(cache);
            Assert.That(calls, Is.EqualTo(3));
        }

        [Test]
        public void DisposeReturnsPromptlyWhileWorkersArePaused()
        {
            var set = SetOf("a", 40);
            TimeSpan DisposeAPausedCache()
            {
                using var firstStarted = new ManualResetEventSlim();
                using var release = new ManualResetEventSlim();
                ChartRatings Rater(BeatmapDifficulty difficulty)
                {
                    firstStarted.Set();
                    release.Wait(HangGuard.Limit);
                    return RatingsFor(difficulty);
                }
                var cache = new RatingCache(CachePath, workers: 2, persist: false, rater: Rater);
                cache.Start(new[] { set });
                HangGuard.Wait(firstStarted, "the first rating to start");
                // Held on a chart until the pause is in place, so the workers have charts left and park instead of running out.
                cache.Pause();
                release.Set();
                Thread.Sleep(100);

                var watch = System.Diagnostics.Stopwatch.StartNew();
                cache.Dispose();
                return watch.Elapsed;
            }

            // A parked worker that Dispose does not wake holds it for the whole join deadline of 2 s on every attempt.
            var enough = TimeSpan.FromSeconds(1);
            Assert.That(Fastest.Of(5, enough, DisposeAPausedCache), Is.LessThan(enough), "parked workers wake and leave instead of waiting out the join deadline");
        }

        [Test]
        public void ADamagedCacheFileNeverReachesTheDrawThread()
        {
            var set = SetOf("a", 2);
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            using (var seed = new RatingCache(CachePath, workers: 1, rater: RatingsFor))
            {
                seed.Start(new[] { set });
                WaitUntilIdle(seed);
            }
            var file = JObject.Parse(File.ReadAllText(CachePath));
            var entries = (JObject)file["entries"]!;
            entries[RatingCache.KeyOf(set.Difficulties[0])] = new JObject { ["length"] = 0, ["ticks"] = 0, ["at"] = JValue.CreateNull() };
            entries[RatingCache.KeyOf(set.Difficulties[1])] = new JObject { ["length"] = 0, ["ticks"] = 0, ["at"] = new JArray(JValue.CreateNull()) };
            File.WriteAllText(CachePath, file.ToString());

            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor);

            Assert.That(cache.TryGet(set.Difficulties[0], out _), Is.False, "an entry without ratings is dropped");
            Assert.That(cache.TryGet(set.Difficulties[1], out _), Is.False, "an entry with a null rating is dropped");

            file.Remove("entries");
            File.WriteAllText(CachePath, file.ToString());
            Assert.DoesNotThrow(() => new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor).Dispose());
        }

        [Test]
        public void AFolderSetIsRatedAgainWhenItsChartFilesChange()
        {
            string setFolder = Path.Combine(folder, "set");
            Directory.CreateDirectory(setFolder);
            File.WriteAllText(Path.Combine(setFolder, "meta.json"), "{}");
            File.WriteAllText(Path.Combine(setFolder, "a.rtm.json"), "{}");
            var set = SetOf("a", 1);
            set.FolderPath = setFolder;
            int calls = 0;
            ChartRatings Rater(BeatmapDifficulty d)
            {
                Interlocked.Increment(ref calls);
                // The real rater stamps what it read; this one stamps the same two files.
                var ratings = RatingsFor(d);
                var files = new[] { "meta.json", "a.rtm.json" }.Select(n => new FileInfo(Path.Combine(setFolder, n))).ToList();
                ratings.Length = files.Sum(f => f.Length);
                ratings.WriteTicks = files.Max(f => f.LastWriteTimeUtc.Ticks);
                return ratings;
            }
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: Rater);
            cache.Start(new[] { set });
            WaitUntilIdle(cache);
            cache.Start(new[] { set });
            WaitUntilIdle(cache);
            Assert.That(calls, Is.EqualTo(1), "nothing changed");

            File.WriteAllText(Path.Combine(setFolder, "a.rtm.json"), "{\"edited\":true}");
            cache.Start(new[] { set });
            WaitUntilIdle(cache);

            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void ThePersistedFileIsWrittenThroughAPerProcessTemporaryName()
        {
            var set = SetOf("a", 1);
            using (var cache = new RatingCache(CachePath, workers: 1, rater: RatingsFor))
            {
                cache.Start(new[] { set });
                WaitUntilIdle(cache);
            }

            Assert.That(File.Exists(CachePath), Is.True);
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(CachePath)!, "*.tmp"), Is.Empty, "the temporary file was moved over the cache");
        }

        [Test]
        public void StarRatingsAtTheModSpeedsEqualTheOfficialModCalculationOnAChartWithTypingSections()
        {
            var difficulty = StreamChart();
            difficulty.TypingSections.Add(new TypingSection { StartTime = ChartTime.FromMilliseconds(20000), EndTime = ChartTime.FromMilliseconds(24000), Text = "type this phrase" });
            difficulty.TypingSections.Add(new TypingSection { StartTime = ChartTime.FromMilliseconds(30000), EndTime = ChartTime.FromMilliseconds(31500), Text = "and another one" });

            var ratings = RatingCache.Rate(difficulty);

            Assert.That(ratings.RatingAt(0.75)!.Sr, Is.EqualTo(OfficialStarRating.Calculate(difficulty, OfficialMods.HalfTime)));
            Assert.That(ratings.RatingAt(1.5)!.Sr, Is.EqualTo(OfficialStarRating.Calculate(difficulty, OfficialMods.DoubleTime)));
            Assert.That(ratings.RatingAt(1.0)!.Sr, Is.EqualTo(OfficialStarRating.Calculate(difficulty, OfficialMods.None)));
            Assert.That(OfficialStarRating.Calculate(difficulty, OfficialMods.DoubleTime), Is.EqualTo(OfficialStarRating.Calculate(difficulty, 1.5)),
                "scaling typing sections at every speed keeps 1.50x equal to double time");
            Assert.That(OfficialStarRating.Calculate(difficulty, OfficialMods.HalfTime), Is.EqualTo(OfficialStarRating.Calculate(difficulty, 0.75)),
                "scaling typing sections at every speed keeps 0.75x equal to half time");
        }

        [Test]
        public void ADifferentSpeedGivesADifferentOfficialStarRating()
        {
            var ratings = RatingCache.Rate(StreamChart());

            Assert.That(ratings.RatingAt(1.5)!.Sr, Is.Not.EqualTo(ratings.RatingAt(1.0)!.Sr));
            Assert.That(ratings.RatingAt(0.75)!.Sr, Is.Not.EqualTo(ratings.RatingAt(1.0)!.Sr));
        }

        [Test]
        public void AChartWithoutAParentSetIsFailedNotThrown()
        {
            var orphan = new BeatmapDifficulty { Name = "orphan", IsLoaded = true };

            var ratings = RatingCache.Rate(orphan);

            Assert.That(ratings.Failed, Is.True);
            Assert.That(ratings.At, Is.Empty);
        }

        [Test]
        public void TryGetInvalidatesFastPathWhenMetaOffsetChangesOnEmptyTimingPointsAndHandlesNullTimingPoint()
        {
            var set = SetOf("offset-check", 1);
            set.Meta = new BeatmapMeta
            {
                Bpm = 140.0,
                Offset = TimeSpan.FromMilliseconds(100),
                TimingPoints = new List<TimingPoint>()
            };
            var diff = set.Difficulties[0];

            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor);
            cache.RateNow(diff);
            Assert.That(cache.TryGet(diff, out _), Is.True);

            // Mutating Meta.Offset on an empty-TimingPoints set must invalidate the fast-path lookup.
            set.Meta.Offset = TimeSpan.FromMilliseconds(250);
            Assert.That(cache.TryGet(diff, out _), Is.False);

            // Restoring the original offset matches the cached entry again.
            set.Meta.Offset = TimeSpan.FromMilliseconds(100);
            Assert.That(cache.TryGet(diff, out _), Is.True);

            // A null TimingPoint entry in Meta.TimingPoints must not throw during fast-path fingerprinting.
            var nullTpSet = SetOf("null-tp", 1);
            nullTpSet.Meta = new BeatmapMeta
            {
                Bpm = 150.0,
                TimingPoints = new List<TimingPoint>
                {
                    null!,
                    new TimingPoint { Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } }
                }
            };
            var nullTpDiff = nullTpSet.Difficulties[0];
            Assert.DoesNotThrow(() => cache.RateNow(nullTpDiff));
            Assert.That(cache.TryGet(nullTpDiff, out _), Is.True);
        }

        [Test]
        public void JsonCacheReloadsFailedSentinelWithoutReratingUntilArchiveChanges()
        {
            string archive = Path.Combine(folder, "broken-json.rtm");
            File.WriteAllText(archive, "bad-v1");
            var set = SetOf("broken-json", 1, archive);
            int seedCalls = 0;

            using (var seed = new RatingCache(CachePath, workers: 1, persist: true, rater: _ =>
            {
                Interlocked.Increment(ref seedCalls);
                throw new InvalidOperationException("synthetic failure");
            }))
            {
                seed.Start(new[] { set });
                WaitUntilIdle(seed);
                Assert.That(seedCalls, Is.EqualTo(1));
            }

            int reloadCalls = 0;
            using (var reloaded = new RatingCache(CachePath, workers: 1, persist: true, rater: d =>
            {
                Interlocked.Increment(ref reloadCalls);
                return RatingsFor(d);
            }))
            {
                reloaded.Start(new[] { set });
                WaitUntilIdle(reloaded);
                Assert.That(reloadCalls, Is.EqualTo(0));
                Assert.That(reloaded.TryGet(set.Difficulties[0], out var failed), Is.True);
                Assert.That(failed.Failed, Is.True);

                DateTime prior = File.GetLastWriteTimeUtc(archive);
                File.WriteAllText(archive, "repaired-v2-payload");
                File.SetLastWriteTimeUtc(archive, prior.AddMinutes(1));

                reloaded.Start(new[] { set });
                WaitUntilIdle(reloaded);
                Assert.That(reloadCalls, Is.EqualTo(1));
                Assert.That(reloaded.TryGet(set.Difficulties[0], out var recovered), Is.True);
                Assert.That(recovered.Failed, Is.False);
            }
        }

        private static BeatmapDifficulty StreamChart()
        {
            var notes = new List<HitNote>();
            const string keys = "asdfjkl;";
            for (int i = 0; i < 120; i++)
                notes.Add(new HitNote { Key = keys[i % 8].ToString(), Time = ChartTime.FromMilliseconds(1000 + i * 100), TypeString = "tap" });
            var difficulty = new BeatmapDifficulty { Name = "Stream", OverallDifficulty = 5, Notes = notes };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { TimingPoints = { new TimingPoint { TimeSeconds = 0, Bpm = 150, TimeSignature = new[] { 4, 4 } } } },
                Difficulties = { difficulty }
            };
            difficulty.ParentSet = set;
            return difficulty;
        }
    }
}
