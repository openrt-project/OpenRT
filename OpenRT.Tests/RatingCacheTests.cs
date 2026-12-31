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
using OpenRT.Storage;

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
            Assert.That(cache.RatingAt(chart, 0.50)!.Rr, Is.EqualTo(seed * 0.50).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 0.75)!.Rr, Is.EqualTo(seed * 0.75).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.0)!.Rr, Is.EqualTo(seed).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.20)!.Rr, Is.EqualTo(seed * 1.20).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.5)!.Rr, Is.EqualTo(seed * 1.5).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 2.00)!.Rr, Is.EqualTo(seed * 2.00).Within(1e-12));
            Assert.That(cache.RatingAt(chart, 1.0 + 1e-9), Is.Not.Null, "a rate within the tolerance is the same rate");
            Assert.That(cache.RatingAt(chart, 1.23), Is.Null, "an off-grid rate has no value, and none is interpolated");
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
            var expected = RatingsFor(sets[0].Difficulties[0]).RatingAt(1.5)!;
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
            ((JArray)file["rates"]!).Add(2.05);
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

        [Test]
        public void AllThirtyOneSpeedsMatchDirectCalculationAndRoundTripExactThousandthsForManiaAndRhythmTyper()
        {
            var rtDiff = StreamChart();
            rtDiff.TypingSections.Add(new TypingSection
            {
                StartTime = ChartTime.FromMilliseconds(20000),
                EndTime = ChartTime.FromMilliseconds(24000),
                Text = "exact speed rating test"
            });

            var maniaNoRolls = ManiaChart(keyCount: 4, scratchMask: 0UL, withRolls: false);
            var maniaWithRolls = ManiaChart(keyCount: 8, scratchMask: 1UL, withRolls: true);

            string dbRoot = Path.Combine(folder, "all31-roundtrip");
            using (var db = OpenRtDatabase.Open(dbRoot))
            {
                var store = new RatingStore(db);
                using var cache = new RatingCache(store, workers: 1, persist: true);

                ChartRatings rtRated = cache.RateNow(rtDiff);
                ChartRatings maniaRated = cache.RateNow(maniaNoRolls);
                ChartRatings rollRated = cache.RateNow(maniaWithRolls);
                cache.Save();

                Assert.That(rtRated.At, Has.Count.EqualTo(31));
                Assert.That(maniaRated.At, Has.Count.EqualTo(31));
                Assert.That(rollRated.At, Has.Count.EqualTo(31));

                foreach (double rate in RatingCache.Rates)
                {
                    // RhythmTyper: bit-identical to direct per-speed RR and OfficialStarRating.
                    RatingResult directRr = RhythmRating.Rate(rtDiff.ParentSet!, rtDiff, rate);
                    double directSr = OfficialStarRating.Calculate(rtDiff, rate);
                    RateRating cachedRt = rtRated.RatingAt(rate)!;
                    Assert.That(cachedRt.RrStatus, Is.EqualTo(directRr.Status), $"RT status at {rate:0.00}x");
                    if (directRr.Rr is double expRr)
                        Assert.That(BitConverter.DoubleToInt64Bits(cachedRt.Rr!.Value), Is.EqualTo(BitConverter.DoubleToInt64Bits(expRr)), $"RT RR bits at {rate:0.00}x");
                    Assert.That(BitConverter.DoubleToInt64Bits(cachedRt.Sr!.Value), Is.EqualTo(BitConverter.DoubleToInt64Bits(directSr)), $"RT SR bits at {rate:0.00}x");

                    // Mania without rolls: bit-identical to direct per-speed CalculateBreakdown.
                    VsrgDifficultyBreakdown directMania = MultiKeyRatingCalculator.Instance.CalculateBreakdown(maniaNoRolls, rate);
                    RateRating cachedMania = maniaRated.RatingAt(rate)!;
                    Assert.That(BitConverter.DoubleToInt64Bits(cachedMania.Rr!.Value), Is.EqualTo(BitConverter.DoubleToInt64Bits(directMania.Overall)), $"Mania no-roll bits at {rate:0.00}x");
                    for (int s = 0; s < SkillsetRatings.Count; s++)
                    {
                        var id = (SkillsetId)s;
                        Assert.That(BitConverter.DoubleToInt64Bits(cachedMania.Skillsets!.Value[id]), Is.EqualTo(BitConverter.DoubleToInt64Bits(directMania.Skillsets[id])), $"Mania {id} bits at {rate:0.00}x");
                    }

                    // Mania with rolls: bit-identical to direct per-speed CalculateBreakdown.
                    VsrgDifficultyBreakdown directRoll = MultiKeyRatingCalculator.Instance.CalculateBreakdown(maniaWithRolls, rate);
                    RateRating cachedRoll = rollRated.RatingAt(rate)!;
                    Assert.That(BitConverter.DoubleToInt64Bits(cachedRoll.Rr!.Value), Is.EqualTo(BitConverter.DoubleToInt64Bits(directRoll.Overall)), $"Mania roll bits at {rate:0.00}x");
                    for (int s = 0; s < SkillsetRatings.Count; s++)
                    {
                        var id = (SkillsetId)s;
                        Assert.That(BitConverter.DoubleToInt64Bits(cachedRoll.Skillsets!.Value[id]), Is.EqualTo(BitConverter.DoubleToInt64Bits(directRoll.Skillsets[id])), $"Mania roll {id} bits at {rate:0.00}x");
                    }
                }
            }

            // Reopen SQLite and verify exact thousandths after packed blob round-trip for every speed.
            using var reopenedDb = OpenRtDatabase.Open(dbRoot);
            var reopenedStore = new RatingStore(reopenedDb);
            using var reopenedCache = new RatingCache(reopenedStore, workers: 1, persist: false);

            foreach (double rate in RatingCache.Rates)
            {
                RatingResult directRr = RhythmRating.Rate(rtDiff.ParentSet!, rtDiff, rate);
                double directSr = OfficialStarRating.Calculate(rtDiff, rate);
                RateRating? persistedRt = reopenedCache.RatingAt(rtDiff, rate);
                Assert.That(persistedRt, Is.Not.Null, $"persisted RT at {rate:0.00}x");
                if (directRr.Rr is double expRr && RatingBlobCodec.TryQuantizeThousandths(expRr, out uint qRr))
                    Assert.That(persistedRt!.Rr, Is.EqualTo(RatingBlobCodec.DequantizeThousandths(qRr)), $"persisted RT RR thousandths at {rate:0.00}x");
                if (RatingBlobCodec.TryQuantizeThousandths(directSr, out uint qSr))
                    Assert.That(persistedRt!.Sr, Is.EqualTo(RatingBlobCodec.DequantizeThousandths(qSr)), $"persisted RT SR thousandths at {rate:0.00}x");

                VsrgDifficultyBreakdown directMania = MultiKeyRatingCalculator.Instance.CalculateBreakdown(maniaNoRolls, rate);
                RateRating? persistedMania = reopenedCache.RatingAt(maniaNoRolls, rate);
                Assert.That(persistedMania, Is.Not.Null, $"persisted Mania at {rate:0.00}x");
                if (RatingBlobCodec.TryQuantizeThousandths(directMania.Overall, out uint qM))
                    Assert.That(persistedMania!.Rr, Is.EqualTo(RatingBlobCodec.DequantizeThousandths(qM)), $"persisted Mania thousandths at {rate:0.00}x");

                VsrgDifficultyBreakdown directRoll = MultiKeyRatingCalculator.Instance.CalculateBreakdown(maniaWithRolls, rate);
                RateRating? persistedRoll = reopenedCache.RatingAt(maniaWithRolls, rate);
                Assert.That(persistedRoll, Is.Not.Null, $"persisted Mania roll at {rate:0.00}x");
                if (RatingBlobCodec.TryQuantizeThousandths(directRoll.Overall, out uint qR))
                    Assert.That(persistedRoll!.Rr, Is.EqualTo(RatingBlobCodec.DequantizeThousandths(qR)), $"persisted Mania roll thousandths at {rate:0.00}x");
            }
        }

        [Test]
        public void WorkOrderRunsVisibleAtChosenSpeedThenTypingNormalThenManiaAllSpeedsThenTypingRemaining()
        {
            var rt1 = SetOf("rt1", 1);
            var rt2 = SetOf("rt2", 1);
            var mania1 = SetOf("mania1", 1);
            mania1.Difficulties[0].Mode = GameMode.Vsrg;
            mania1.Difficulties[0].KeyCount = 4;

            var jobs = new List<(string Name, double[] Rates)>();
            ChartRatings SubsetRater(BeatmapDifficulty d, IReadOnlyList<double> rates)
            {
                lock (jobs) jobs.Add((d.Name, rates.ToArray()));
                double seed = d.Name.Length + 10.0;
                var ratings = new ChartRatings();
                foreach (double rate in rates)
                {
                    ratings.At.Add(new RateRating
                    {
                        Rate = rate,
                        RrStatus = RatingStatus.Rated,
                        Rr = Math.Round(seed * rate, 3),
                        Sr = Math.Round(seed * 0.5 * rate, 3)
                    });
                }
                return ratings;
            }

            string dbRoot = Path.Combine(folder, "work-order");
            using var db = OpenRtDatabase.Open(dbRoot);
            var store = new RatingStore(db);
            using var cache = new RatingCache(store, SubsetRater, workers: 1, persist: true);
            var shown = new ShownRatings(cache);
            shown.Rate = 1.25;

            cache.Pause();
            cache.Start(new[] { rt1, mania1, rt2 });
            cache.Prioritize(new[] { rt2.Difficulties[0] });

            // Before any work runs, both 1.00x and 1.25x are pending (never interpolated).
            Assert.That(shown.Of(rt2.Difficulties[0]).State, Is.EqualTo(ShownState.Pending));
            Assert.That(cache.RatingAt(rt2.Difficulties[0], 1.25), Is.Null);

            cache.Resume();
            WaitUntilIdle(cache);

            // Exact work order:
            // 1. Visible/prioritized rt2 at chosen speed 1.25x
            // 2. RhythmTyper charts at 1.00x (rt1, rt2)
            // 3. Mania chart across all 31 speeds in a single job (mania1)
            // 4. RhythmTyper charts for remaining speeds (rt1: 30 speeds; rt2: 29 speeds since 1.25x & 1.00x already done!)
            Assert.That(jobs, Has.Count.EqualTo(6));
            Assert.That(jobs[0].Name, Is.EqualTo("rt2 0"));
            Assert.That(jobs[0].Rates, Is.EqualTo(new[] { 1.25 }));

            Assert.That(jobs[1].Name, Is.EqualTo("rt1 0"));
            Assert.That(jobs[1].Rates, Is.EqualTo(new[] { 1.0 }));

            Assert.That(jobs[2].Name, Is.EqualTo("rt2 0"));
            Assert.That(jobs[2].Rates, Is.EqualTo(new[] { 1.0 }));

            Assert.That(jobs[3].Name, Is.EqualTo("mania1 0"));
            Assert.That(jobs[3].Rates, Is.EqualTo(RatingCache.Rates.ToArray()));

            Assert.That(jobs[4].Name, Is.EqualTo("rt1 0"));
            Assert.That(jobs[4].Rates, Has.Length.EqualTo(30));
            Assert.That(jobs[4].Rates, Does.Not.Contain(1.0));

            Assert.That(jobs[5].Name, Is.EqualTo("rt2 0"));
            Assert.That(jobs[5].Rates, Has.Length.EqualTo(29));
            Assert.That(jobs[5].Rates, Does.Not.Contain(1.0));
            Assert.That(jobs[5].Rates, Does.Not.Contain(1.25));

            // Every chart now has all 31 speeds in memory and persisted to SQLite.
            Assert.That(cache.Computed, Is.EqualTo(3));
            foreach (var diff in new[] { rt1.Difficulties[0], rt2.Difficulties[0], mania1.Difficulties[0] })
            {
                foreach (double rate in RatingCache.Rates)
                    Assert.That(cache.RatingAt(diff, rate), Is.Not.Null, $"{diff.Name} at {rate:0.00}x");
            }
        }

        [Test]
        public void PartialOneXTypingRatingSurvivesRestartAndMergesRemainingThirtySpeedsLosslesslyInSqlite()
        {
            var rt = SetOf("partial-rt", 1);
            var diff = rt.Difficulties[0];
            string dbRoot = Path.Combine(folder, "partial-merge");

            // Session 1: persist ONLY 1.00x to SQLite (as if app closed right after Tier 2).
            using (var db1 = OpenRtDatabase.Open(dbRoot))
            {
                var store1 = new RatingStore(db1);
                using var cache1 = new RatingCache(store1, (d, rates) =>
                {
                    var r = new ChartRatings();
                    foreach (double rate in rates)
                        r.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Rated, Rr = Math.Round(17.5 * rate, 3), Sr = Math.Round(5.2 * rate, 3) });
                    return r;
                }, workers: 1, persist: true);

                cache1.Prioritize(new[] { diff }, 1.0);
                WaitUntilIdle(cache1);
                cache1.Save();

                var shown1 = new ShownRatings(cache1);
                shown1.Rate = 1.0;
                Assert.That(shown1.Of(diff).State, Is.EqualTo(ShownState.Rated));
                shown1.Rate = 1.25;
                Assert.That(shown1.Of(diff).State, Is.EqualTo(ShownState.Pending), "uncalculated speed stays pending, never interpolated");
                Assert.That(cache1.RatingAt(diff, 1.25), Is.Null);
            }

            // Session 2: reopen DB -> 1.00x is loaded immediately without re-rating it; Start computes ONLY the remaining 30 speeds.
            var session2Jobs = new List<double[]>();
            using (var db2 = OpenRtDatabase.Open(dbRoot))
            {
                var store2 = new RatingStore(db2);
                using var cache2 = new RatingCache(store2, (d, rates) =>
                {
                    lock (session2Jobs) session2Jobs.Add(rates.ToArray());
                    var r = new ChartRatings();
                    foreach (double rate in rates)
                        r.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Rated, Rr = Math.Round(17.5 * rate, 3), Sr = Math.Round(5.2 * rate, 3) });
                    return r;
                }, workers: 1, persist: true);

                Assert.That(cache2.RatingAt(diff, 1.0)!.Rr, Is.EqualTo(17.5).Within(0.001));
                Assert.That(cache2.RatingAt(diff, 1.25), Is.Null);

                cache2.Start(new[] { rt });
                WaitUntilIdle(cache2);
                cache2.Save();

                Assert.That(session2Jobs, Has.Count.EqualTo(1));
                Assert.That(session2Jobs[0], Has.Length.EqualTo(30));
                Assert.That(session2Jobs[0], Does.Not.Contain(1.0));
                Assert.That(cache2.RatingAt(diff, 1.0)!.Rr, Is.EqualTo(17.5).Within(0.001));
                Assert.That(cache2.RatingAt(diff, 1.25)!.Rr, Is.EqualTo(Math.Round(17.5 * 1.25, 3)).Within(0.001));
            }

            // Session 3: reopen DB -> all 31 speeds are present in SQLite, 0 re-rates needed!
            int session3Calls = 0;
            using (var db3 = OpenRtDatabase.Open(dbRoot))
            {
                var store3 = new RatingStore(db3);
                using var cache3 = new RatingCache(store3, (d, rates) =>
                {
                    Interlocked.Increment(ref session3Calls);
                    return RatingsFor(d);
                }, workers: 1, persist: false);

                cache3.Start(new[] { rt });
                WaitUntilIdle(cache3);

                Assert.That(session3Calls, Is.EqualTo(0));
                foreach (double rate in RatingCache.Rates)
                {
                    RateRating? loaded = cache3.RatingAt(diff, rate);
                    Assert.That(loaded, Is.Not.Null, $"rate {rate:0.00}x");
                    Assert.That(loaded!.Rr, Is.EqualTo(Math.Round(17.5 * rate, 3)).Within(0.001));
                    Assert.That(loaded.Sr, Is.EqualTo(Math.Round(5.2 * rate, 3)).Within(0.001));
                }
            }
        }

        [Test]
        public void WarmSpeedSwitchingAcrossCachedLibraryPerformsZeroAllocations()
        {
            var set = SetOf("speed-switch", 32);
            using var cache = new RatingCache(CachePath, workers: 1, persist: false, rater: RatingsFor);
            var shown = new ShownRatings(cache);
            foreach (var diff in set.Difficulties) cache.RateNow(diff);

            // Warm up slot lookup cache and formatted hundredths text across all 31 speeds.
            IReadOnlyList<double> rates = RatingCache.Rates;
            for (int r = 0; r < rates.Count; r++)
            {
                shown.Rate = rates[r];
                for (int i = 0; i < set.Difficulties.Count; i++)
                    _ = shown.Of(set.Difficulties[i]);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int r = 0; r < rates.Count; r++)
            {
                shown.Rate = rates[r];
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    var displayed = shown.Of(set.Difficulties[i]);
                    if (displayed.State != ShownState.Rated || displayed.TileValue.Length == 0)
                        Assert.Fail($"unexpected state at {rates[r]:0.00}x");
                }
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0L), "warm speed switches across cached rows must allocate zero bytes");
        }

        [Test]
        public void TransientFollowUpFailurePreservesValidPartialRatingsInWorkAndRateNow()
        {
            var rt = SetOf("transient-fail", 1);
            var diff = rt.Difficulties[0];
            bool failFollowUp = true;

            ChartRatings SubsetRater(BeatmapDifficulty d, IReadOnlyList<double> rates)
            {
                if (rates.Count == 1 && Math.Abs(rates[0] - 1.0) <= ChartRatings.RateTolerance)
                {
                    var partial = new ChartRatings();
                    partial.At.Add(new RateRating { Rate = 1.0, RrStatus = RatingStatus.Rated, Rr = 14.2, Sr = 4.1 });
                    return partial;
                }
                if (failFollowUp)
                    return new ChartRatings { Failed = true };

                var full = new ChartRatings();
                foreach (double rate in rates)
                    full.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Rated, Rr = Math.Round(14.2 * rate, 3), Sr = Math.Round(4.1 * rate, 3) });
                return full;
            }

            string dbRoot = Path.Combine(folder, "transient-failure");
            using var db = OpenRtDatabase.Open(dbRoot);
            var store = new RatingStore(db);
            using var cache = new RatingCache(store, SubsetRater, workers: 1, persist: false);

            cache.Start(new[] { rt });
            WaitUntilIdle(cache);

            Assert.That(cache.TryGet(diff, out var afterWork), Is.True);
            Assert.That(afterWork.Failed, Is.False);
            Assert.That(afterWork.At, Has.Count.EqualTo(1));
            Assert.That(afterWork.RatingAt(1.0)!.Rr, Is.EqualTo(14.2).Within(1e-9));
            Assert.That(cache.Computed, Is.EqualTo(0));
            Assert.That(cache.Progress, Is.EqualTo(1));

            ChartRatings afterRateNow = cache.RateNow(diff);
            Assert.That(afterRateNow.Failed, Is.False);
            Assert.That(afterRateNow.At, Has.Count.EqualTo(1));
            Assert.That(afterRateNow.RatingAt(1.0)!.Rr, Is.EqualTo(14.2).Within(1e-9));
            Assert.That(cache.Progress, Is.EqualTo(1));

            failFollowUp = false;
            ChartRatings recovered = cache.RateNow(diff);
            Assert.That(recovered.Failed, Is.False);
            Assert.That(recovered.At, Has.Count.EqualTo(31));
            Assert.That(recovered.RatingAt(1.0)!.Rr, Is.EqualTo(14.2).Within(1e-9));
            Assert.That(recovered.RatingAt(1.5)!.Rr, Is.EqualTo(Math.Round(14.2 * 1.5, 3)).Within(1e-9));
        }

        [Test]
        public void RateNowDoesNotMergePreviousChartPartialWhenFileHashChangesOnDisk()
        {
            var rt = SetOf("hash-change", 1);
            var diff = rt.Difficulties[0];
            diff.ChartHash = "hash-old";
            bool hashChanged = false;

            ChartRatings SubsetRater(BeatmapDifficulty d, IReadOnlyList<double> rates)
            {
                var ratings = new ChartRatings { ChartHash = hashChanged ? "hash-new" : "hash-old" };
                double seed = hashChanged ? 22.2 : 11.1;
                foreach (double rate in rates)
                    ratings.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Rated, Rr = Math.Round(seed * rate, 3), Sr = Math.Round(seed * 0.5 * rate, 3) });
                return ratings;
            }

            string dbRoot = Path.Combine(folder, "hash-change");
            using var db = OpenRtDatabase.Open(dbRoot);
            var store = new RatingStore(db);
            using var cache = new RatingCache(store, SubsetRater, workers: 1, persist: false);

            cache.Prioritize(new[] { diff }, 1.0);
            WaitUntilIdle(cache);
            Assert.That(cache.RatingAt(diff, 1.0)!.Rr, Is.EqualTo(11.1).Within(1e-9));

            hashChanged = true;
            ChartRatings updated = cache.RateNow(diff);
            Assert.That(updated.ChartHash, Is.EqualTo("hash-new"));
            Assert.That(updated.RatingAt(1.0), Is.Null);
            Assert.That(updated.RatingAt(1.25)!.Rr, Is.EqualTo(Math.Round(22.2 * 1.25, 3)).Within(1e-9));
        }

        [Test]
        public void ConcurrentWorkPartialAndRateNowNeverLoseSpeeds()
        {
            var set = SetOf("concurrent-merge", 17);
            using var firstWorkEntered = new ManualResetEventSlim();
            using var firstWorkRelease = new ManualResetEventSlim();
            var raceWorkEntered = new ManualResetEventSlim[16];
            var raceWorkRelease = new ManualResetEventSlim[16];
            for (int i = 0; i < 16; i++)
            {
                raceWorkEntered[i] = new ManualResetEventSlim();
                raceWorkRelease[i] = new ManualResetEventSlim();
            }

            try
            {
                var diffIndex = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < set.Difficulties.Count; i++)
                    diffIndex[set.Difficulties[i].Name] = i;

                ChartRatings SubsetRater(BeatmapDifficulty d, IReadOnlyList<double> rates)
                {
                    int idx = diffIndex[d.Name];
                    var ratings = new ChartRatings();
                    foreach (double rate in rates)
                        ratings.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Rated, Rr = Math.Round((idx + 5.0) * rate, 3), Sr = Math.Round((idx + 2.0) * rate, 3) });

                    if (idx == 0 && rates.Count == 1)
                    {
                        firstWorkEntered.Set();
                        firstWorkRelease.Wait(HangGuard.Limit);
                    }
                    else if (idx > 0 && rates.Count == 1)
                    {
                        raceWorkEntered[idx - 1].Set();
                        raceWorkRelease[idx - 1].Wait(HangGuard.Limit);
                    }
                    else if (idx > 0 && rates.Count == RatingCache.Rates.Count)
                    {
                        raceWorkRelease[idx - 1].Set();
                    }
                    return ratings;
                }

                string dbRoot = Path.Combine(folder, "concurrent-merge");
                using var db = OpenRtDatabase.Open(dbRoot);
                var store = new RatingStore(db);
                using var cache = new RatingCache(store, SubsetRater, workers: 1, persist: false);

                // Case 1: RateNow finishes all 31 speeds while Work is still computing 1.00x.
                var first = set.Difficulties[0];
                cache.Prioritize(new[] { first }, 1.0);
                HangGuard.Wait(firstWorkEntered, "worker to enter 1.00x rating");
                ChartRatings fromRateNow = cache.RateNow(first);
                Assert.That(fromRateNow.At, Has.Count.EqualTo(31));
                firstWorkRelease.Set();
                WaitUntilIdle(cache);

                Assert.That(cache.TryGet(first, out var mergedFirst), Is.True);
                Assert.That(mergedFirst.At, Has.Count.EqualTo(31));
                foreach (double rate in RatingCache.Rates)
                    Assert.That(mergedFirst.RatingAt(rate), Is.Not.Null, $"first diff missing {rate:0.00}x");

                // Case 2: Work (1-speed) and RateNow (31-speed) race to commit simultaneously.
                for (int i = 1; i <= 16; i++)
                {
                    var diff = set.Difficulties[i];
                    cache.Prioritize(new[] { diff }, 1.0);
                    HangGuard.Wait(raceWorkEntered[i - 1], $"worker to enter diff {i}");
                    ChartRatings rated = cache.RateNow(diff);
                    Assert.That(rated.At, Has.Count.EqualTo(31));
                    WaitUntilIdle(cache);

                    Assert.That(cache.TryGet(diff, out var stored), Is.True);
                    Assert.That(stored.At, Has.Count.EqualTo(31), $"diff {i} lost speeds");
                    foreach (double rate in RatingCache.Rates)
                        Assert.That(stored.RatingAt(rate), Is.Not.Null, $"diff {i} missing {rate:0.00}x");
                }
            }
            finally
            {
                for (int i = 0; i < 16; i++)
                {
                    raceWorkEntered[i].Dispose();
                    raceWorkRelease[i].Dispose();
                }
            }
        }

        [Test]
        public void PrioritizeClearsStaleDeferredUrgentEntries()
        {
            var setA = SetOf("urge-a", 1);
            var setB = SetOf("urge-b", 1);
            var setC = SetOf("urge-c", 1);
            var diffA = setA.Difficulties[0];
            var diffB = setB.Difficulties[0];
            var diffC = setC.Difficulties[0];

            using var diffAStarted = new ManualResetEventSlim();
            using var releaseA = new ManualResetEventSlim();
            using var diffBStarted = new ManualResetEventSlim();
            var jobs = new List<(string Name, double Rate)>();

            ChartRatings SubsetRater(BeatmapDifficulty d, IReadOnlyList<double> rates)
            {
                lock (jobs)
                {
                    foreach (double rate in rates)
                        jobs.Add((d.Name, rate));
                }
                if (d == diffA && rates.Count == 1 && Math.Abs(rates[0] - 1.0) <= ChartRatings.RateTolerance)
                {
                    diffAStarted.Set();
                    releaseA.Wait(HangGuard.Limit);
                }
                else if (d == diffB)
                {
                    diffBStarted.Set();
                }

                var ratings = new ChartRatings();
                foreach (double rate in rates)
                    ratings.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Rated, Rr = Math.Round(12.0 * rate, 3), Sr = Math.Round(4.0 * rate, 3) });
                return ratings;
            }

            string dbRoot = Path.Combine(folder, "urge-deferred");
            using var db = OpenRtDatabase.Open(dbRoot);
            var store = new RatingStore(db);
            using var cache = new RatingCache(store, SubsetRater, workers: 2, persist: false);

            // Worker 1 holds diffA in flight at 1.00x.
            cache.Prioritize(new[] { diffA }, 1.0);
            HangGuard.Wait(diffAStarted, "worker 1 to start diffA at 1.00x");

            // Worker 2 pops (diffA, 1.25) -> deferredUrgent[diffA], then claims (diffB, 1.25).
            cache.Prioritize(new[] { diffA, diffB }, 1.25);
            HangGuard.Wait(diffBStarted, "worker 2 to defer diffA and start diffB at 1.25x");

            // A new Prioritize call replaces urgent work and must also clear stale deferredUrgent[diffA].
            cache.Prioritize(new[] { diffC }, 1.50);
            releaseA.Set();
            WaitUntilIdle(cache);

            Assert.That(cache.RatingAt(diffA, 1.0), Is.Not.Null);
            Assert.That(cache.RatingAt(diffA, 1.25), Is.Null, "stale deferredUrgent entry for diffA at 1.25x must not run");
            Assert.That(cache.RatingAt(diffB, 1.25), Is.Not.Null);
            Assert.That(cache.RatingAt(diffC, 1.50), Is.Not.Null);
            Assert.That(jobs.Any(j => j.Name == diffA.Name && Math.Abs(j.Rate - 1.25) <= ChartRatings.RateTolerance), Is.False);
        }

        private static BeatmapDifficulty ManiaChart(int keyCount, ulong scratchMask, bool withRolls)
        {
            var notes = new List<HitNote>();
            double t = 500.0;
            for (int i = 0; i < 180; i++)
            {
                t += (i % 3 == 0) ? 75.0 : 95.0;
                byte col = (byte)(i % keyCount);
                bool isHold = i % 10 == 0;
                notes.Add(new HitNote
                {
                    Column = col,
                    Time = TimeSpan.FromMilliseconds(t),
                    TypeString = isHold ? "hold" : "tap",
                    Duration = isHold ? TimeSpan.FromMilliseconds(180.0) : null
                });
                if (i % 4 == 0)
                    notes.Add(new HitNote { Column = (byte)((col + 1) % keyCount), Time = TimeSpan.FromMilliseconds(t), TypeString = "tap" });
            }
            if (withRolls)
            {
                notes.Add(new HitNote
                {
                    Column = 0,
                    TypeString = "roll",
                    RawStartTime = TimeSpan.FromMilliseconds(1500.0),
                    EndTime = TimeSpan.FromMilliseconds(3750.0)
                });
            }
            var diff = new BeatmapDifficulty
            {
                Name = $"Mania-{keyCount}K-rolls-{withRolls}",
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = 7.0,
                Notes = notes,
                IsLoaded = true
            };
            var set = new BeatmapSet
            {
                SetKey = diff.Name,
                FolderPath = "charts/" + diff.Name,
                Meta = new BeatmapMeta { Bpm = 160.0 },
                Difficulties = { diff }
            };
            diff.ParentSet = set;
            return diff;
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
