using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using static OpenRT.Tests.SearchTestData;

namespace OpenRT.Tests
{
    /// <summary>The OD override's ratings: the official calculation at an overridden OD, and the in-memory cache song select reads.</summary>
    [TestFixture]
    public class OdOverrideRatingTests
    {
        private string folder = "";

        [SetUp]
        public void CreateFolder()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-od-override-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private static BeatmapDifficulty SteadyChart(double overallDifficulty)
        {
            var notes = new List<HitNote>();
            const string keys = "asdfjkl;";
            for (int i = 0; i < 120; i++)
                notes.Add(new HitNote { Key = keys[i % keys.Length].ToString(), StartTime = ChartTime.FromMilliseconds(1000 + i * 110), TypeString = "tap" });
            var difficulty = new BeatmapDifficulty { Name = "Chart", OverallDifficulty = overallDifficulty, Notes = notes };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { TimingPoints = { new TimingPoint { TimeSeconds = 0, Bpm = 150, TimeSignature = new[] { 4, 4 } } } },
                Difficulties = { difficulty }
            };
            difficulty.ParentSet = set;
            return difficulty;
        }

        private static string Fixed(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        private static readonly OfficialMods[] AllSpeeds =
            { OfficialMods.None, OfficialMods.DoubleTime, OfficialMods.Nightcore, OfficialMods.HalfTime, OfficialMods.Daycore };

        // ---- the official calculation -----------------------------------------------------------------------------

        [TestCase(0.0)]
        [TestCase(4.5)]
        [TestCase(8.0)]
        [TestCase(10.0)]
        [TestCase(11.0)]
        public void StarsAtAnOverrideEqualTheOfficialCalculationOfAChartWithThatOd(double od)
        {
            var chart = SteadyChart(6);
            var sameChartAtThatOd = SteadyChart(od);

            foreach (var mods in AllSpeeds)
            {
                Assert.That(OfficialStarRating.Calculate(chart, mods, od), Is.EqualTo(OfficialStarRating.Calculate(sameChartAtThatOd, mods)), mods.ToString());
            }
        }

        [Test]
        public void AnOverrideEqualToTheChartsOwnOdChangesNothing()
        {
            var chart = SteadyChart(7.3);

            foreach (var mods in AllSpeeds)
                Assert.That(OfficialStarRating.Calculate(chart, mods, 7.3), Is.EqualTo(OfficialStarRating.Calculate(chart, mods)), mods.ToString());
        }

        [Test]
        public void TheOverridesOdChangesTheStars()
        {
            var chart = SteadyChart(6);

            Assert.That(OfficialStarRating.Calculate(chart, OfficialMods.None, 0), Is.Not.EqualTo(OfficialStarRating.Calculate(chart, OfficialMods.None, 11)));
            Assert.That(OfficialStarRating.Calculate(chart, OfficialMods.None, 11), Is.Not.EqualTo(OfficialStarRating.Calculate(chart, OfficialMods.None, 10)),
                "the formula keeps reacting between OD 10 and OD 11");
        }

        [Test]
        public void ASpeedModTransformsTheOverrideAsItTransformsAChartsOd()
        {
            var chart = SteadyChart(6);
            var inputAtOverride = OfficialFormulaInput.FromDifficulty(chart, OfficialMods.DoubleTime, 8.0);

            Assert.That(inputAtOverride.OverallDifficulty, Is.EqualTo(OfficialModTransforms.TransformOverallDifficulty(8.0, OfficialMods.DoubleTime)));
            Assert.That(OfficialFormulaInput.FromDifficulty(chart, OfficialMods.HalfTime, 8.0).OverallDifficulty,
                Is.EqualTo(OfficialModTransforms.TransformOverallDifficulty(8.0, OfficialMods.HalfTime)));
            Assert.That(OfficialFormulaInput.FromDifficulty(chart, OfficialMods.None, 8.0).OverallDifficulty, Is.EqualTo(8.0));
            Assert.That(inputAtOverride.Notes[0].StartTime, Is.EqualTo(OfficialFormulaInput.FromDifficulty(chart, OfficialMods.DoubleTime).Notes[0].StartTime),
                "the notes are scaled by the speed alone");
        }

        [TestCase(0.0)]
        [TestCase(9.0)]
        [TestCase(11.0)]
        public void PerformanceAtAnOverrideEqualsTheOfficialCalculationOfAChartWithThatOd(double od)
        {
            var chart = SteadyChart(6);
            var sameChartAtThatOd = SteadyChart(od);
            var judgments = new OfficialJudgments(100, 10, 5, 3);

            foreach (var mods in AllSpeeds)
            {
                Assert.That(OfficialPerformance.Calculate(chart, 96.5, judgments, mods, od),
                    Is.EqualTo(OfficialPerformance.Calculate(sameChartAtThatOd, 96.5, judgments, mods)), mods.ToString());
            }
        }

        [Test]
        public void TheResultsTileShowsThePerformanceAtTheOverride()
        {
            var chart = SteadyChart(6);
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);
            var expected = OfficialPerformance.Calculate(SteadyChart(9), 96.5, PlayRating.ToOfficial(judgments), OfficialMods.DoubleTime);

            string? withOverride = PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.5, 96.5, judgments, OfficialMods.DoubleTime, overallDifficulty: 9.0);
            string? withoutOverride = PlayRating.NumberFor(true, chart.ParentSet!, chart, 1.5, 96.5, judgments, OfficialMods.DoubleTime);

            Assert.That(withOverride, Is.EqualTo(Fixed(expected)));
            Assert.That(withOverride, Is.Not.EqualTo(withoutOverride));
        }

        [Test]
        public void TheOverrideDoesNotChangeTheRhythmScore()
        {
            var chart = SteadyChart(6);
            var judgments = new JudgmentCounts(100, 10, 5, 3, 1, 1);

            Assert.That(PlayRating.NumberFor(false, chart.ParentSet!, chart, 1.0, 96.5, judgments, OfficialMods.None, overallDifficulty: 11.0),
                Is.EqualTo(PlayRating.NumberFor(false, chart.ParentSet!, chart, 1.0, 96.5, judgments, OfficialMods.None)));
        }

        // ---- the in-memory cache ----------------------------------------------------------------------------------

        // A rating that depends on the OD and the chart, so a mix-up of either shows: stars = (OD + name length / 100) * rate.
        private static ChartRatings Fake(BeatmapDifficulty difficulty, double od)
        {
            var ratings = new ChartRatings();
            foreach (double rate in RatingCache.Rates)
                ratings.At.Add(new RateRating { Rate = rate, RrStatus = RatingStatus.Unrated, Sr = (od + difficulty.Name.Length / 100.0) * rate });
            return ratings;
        }

        private static double Expected(BeatmapDifficulty difficulty, double od, double rate = 1.0) => (od + difficulty.Name.Length / 100.0) * rate;

        private static BeatmapSet Library(params string[] names) => Set("Song", difficulties: names.Select(n => Diff(n)).ToArray());

        private static void WaitFor(Func<bool> condition, string what)
        {
            HangGuard.Until(condition, what);
        }

        private static bool Rated(OdOverrideRatings ratings, BeatmapSet set) =>
            set.Difficulties.All(d => ratings.TryGet(d, out _));

        [Test]
        public void NothingIsKnownWhileThereIsNoOverride()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a");
            ratings.Start(new[] { set });

            Assert.That(ratings.Od, Is.Null);
            Assert.That(ratings.TryGet(set.Difficulties[0], out _), Is.False);
        }

        [Test]
        public void AnOverrideRatesTheWholeLibraryAtItsOd()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a", "bb", "ccc");
            ratings.Start(new[] { set });

            ratings.SetOd(8.5);
            WaitFor(() => Rated(ratings, set), "every chart to be rated");

            foreach (var difficulty in set.Difficulties)
            {
                Assert.That(ratings.TryGet(difficulty, out var known), Is.True);
                Assert.That(known.RatingAt(1.0)!.Sr, Is.EqualTo(Expected(difficulty, 8.5)).Within(1e-12));
                Assert.That(known.RatingAt(1.5)!.Sr, Is.EqualTo(Expected(difficulty, 8.5, 1.5)).Within(1e-12));
                Assert.That(known.RatingAt(0.75)!.Sr, Is.EqualTo(Expected(difficulty, 8.5, 0.75)).Within(1e-12));
            }
        }

        [Test]
        public void AnOverrideSetBeforeTheLibraryIsKnownRatesItOnceTheLibraryArrives()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a", "bb");
            ratings.SetOd(3.0);

            ratings.Start(new[] { set });
            WaitFor(() => Rated(ratings, set), "every chart to be rated");

            Assert.That(ratings.TryGet(set.Difficulties[1], out var known), Is.True);
            Assert.That(known.RatingAt(1.0)!.Sr, Is.EqualTo(Expected(set.Difficulties[1], 3.0)).Within(1e-12));
        }

        [Test]
        public void ChangingTheOdDropsTheOldRatingsAtOnceAndRatesAgain()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a", "bb");
            ratings.Start(new[] { set });
            ratings.SetOd(5.0);
            WaitFor(() => Rated(ratings, set), "the first pass");
            ratings.Pause();

            ratings.SetOd(9.0);

            Assert.That(ratings.TryGet(set.Difficulties[0], out _), Is.False, "no chart shows the stars of the old OD");
            ratings.Resume();
            WaitFor(() => Rated(ratings, set), "the second pass");
            ratings.TryGet(set.Difficulties[0], out var known);
            Assert.That(known.RatingAt(1.0)!.Sr, Is.EqualTo(Expected(set.Difficulties[0], 9.0)).Within(1e-12));
        }

        [Test]
        public void ClearingTheOverrideDropsTheRatings()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a");
            ratings.Start(new[] { set });
            ratings.SetOd(5.0);
            WaitFor(() => Rated(ratings, set), "the pass");

            ratings.SetOd(null);

            Assert.That(ratings.Od, Is.Null);
            Assert.That(ratings.TryGet(set.Difficulties[0], out _), Is.False);
        }

        [Test]
        public void RatingHoldsWhilePausedAndContinuesOnResume()
        {
            int rated = 0;
            using var ratings = new OdOverrideRatings((d, od) =>
            {
                Interlocked.Increment(ref rated);
                return Fake(d, od);
            });
            var set = Library("a", "bb", "ccc");
            ratings.Start(new[] { set });
            ratings.Pause();

            ratings.SetOd(6.0);
            Thread.Sleep(150);

            Assert.That(Volatile.Read(ref rated), Is.EqualTo(0), "nothing is rated during a play");

            ratings.Resume();
            WaitFor(() => Rated(ratings, set), "the pass after the pause");
            Assert.That(Volatile.Read(ref rated), Is.EqualTo(3));
        }

        [Test]
        public void ProgressChangesWhenTheOverrideChangesAndWhenRatingsArrive()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a");
            ratings.Start(new[] { set });
            int idle = ratings.Progress;

            // Held, so that no rating can arrive before the count is read.
            ratings.Pause();
            ratings.SetOd(5.0);
            int changed = ratings.Progress;
            Assert.That(changed, Is.Not.EqualTo(idle));
            ratings.Resume();

            // A rating is stored first and counted right after, so that whoever sees the count change finds the rating.
            WaitFor(() => ratings.Progress != changed, "the progress to change");
            Assert.That(Rated(ratings, set), Is.True, "the rating is there once the progress has changed");
        }

        [Test]
        public void AHeldKeyChangingTheOdTwentyTimesRatesEachChartOnceAtTheLastValue()
        {
            var set = Library("a", "bb", "ccc");
            const int attempts = 20;
            var burst = new System.Diagnostics.Stopwatch();
            System.Collections.Concurrent.ConcurrentBag<(string Name, double Od)> calls;
            OdOverrideRatings pressed;

            // A stall in the middle of the presses can outlast the settling delay and start a pass at a value on the way, which
            // says nothing about the ratings: the presses are repeated on a fresh cache until a run of them has no stall.
            for (int attempt = 1; ; attempt++)
            {
                var made = new System.Collections.Concurrent.ConcurrentBag<(string Name, double Od)>();
                calls = made;
                pressed = new OdOverrideRatings((d, od) =>
                {
                    made.Add((d.Name, od));
                    return Fake(d, od);
                });
                pressed.Start(new[] { set });

                burst.Restart();
                for (int i = 1; i <= 20; i++) pressed.SetOd(i / 2.0);
                burst.Stop();

                if (burst.ElapsedMilliseconds < OdOverrideRatings.SettleMs / 2 || attempt == attempts) break;
                pressed.Dispose();
            }

            using var ratings = pressed;
            Assume.That(burst.ElapsedMilliseconds, Is.LessThan(OdOverrideRatings.SettleMs / 2), "the presses ran without a stall");

            WaitFor(() => Rated(ratings, set), "the pass at the settled value");
            Thread.Sleep(OdOverrideRatings.SettleMs);
            Assert.That(calls.Count, Is.EqualTo(3), "one rating per chart, not one pass per step");
            Assert.That(calls.Select(c => c.Od).Distinct(), Is.EqualTo(new[] { 10.0 }));
        }

        [Test]
        public void NothingIsRatedInTheBackgroundBeforeTheValueHasSettled()
        {
            int testThread = Environment.CurrentManagedThreadId;
            bool askingOnDemand = false;
            var sinceChange = new System.Diagnostics.Stopwatch();
            var unaskedAt = new System.Collections.Concurrent.ConcurrentQueue<TimeSpan>();
            using var ratings = new OdOverrideRatings((d, od) =>
            {
                if (!(askingOnDemand && Environment.CurrentManagedThreadId == testThread)) unaskedAt.Enqueue(sinceChange.Elapsed);
                return Fake(d, od);
            });
            var set = Library("a", "bb");
            ratings.Start(new[] { set });

            sinceChange.Start();
            ratings.SetOd(6.0);
            askingOnDemand = true;
            var onDemand = ratings.RateNow(set.Difficulties[0]);
            askingOnDemand = false;

            Assert.That(onDemand!.RatingAt(1.0)!.Sr, Is.EqualTo(Expected(set.Difficulties[0], 6.0)).Within(1e-12), "rating on demand works at once");
            WaitFor(() => Rated(ratings, set), "the pass after the value settled");

            // When each rating ran, not what had run after a sleep: a slow machine can oversleep the whole settling delay. Half
            // the delay leaves room for a timer that fires a little early.
            Assert.That(unaskedAt, Is.Not.Empty.And.All.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(OdOverrideRatings.SettleMs / 2)));
        }

        [Test]
        public void APlayDuringTheSettlingDelayKeepsTheRatingHeldUntilItEnds()
        {
            int rated = 0;
            using var ratings = new OdOverrideRatings((d, od) =>
            {
                Interlocked.Increment(ref rated);
                return Fake(d, od);
            });
            var set = Library("a", "bb");
            ratings.Start(new[] { set });

            var sinceChange = System.Diagnostics.Stopwatch.StartNew();
            ratings.SetOd(6.0);
            ratings.Pause();
            Assume.That(sinceChange.ElapsedMilliseconds, Is.LessThan(OdOverrideRatings.SettleMs / 2), "the play began before the value settled");
            Thread.Sleep(OdOverrideRatings.SettleMs * 2);
            Assert.That(Volatile.Read(ref rated), Is.EqualTo(0), "the value settled during a play");

            ratings.Resume();
            WaitFor(() => Rated(ratings, set), "the pass after the play");
        }

        [Test]
        public void TheOverrideCacheNeverWritesAFileOfItsOwn()
        {
            string before = Directory.GetCurrentDirectory();
            string work = Path.Combine(folder, "work");
            Directory.CreateDirectory(work);
            Directory.SetCurrentDirectory(work);
            try
            {
                var set = Library("a", "bb");
                using (var ratings = new OdOverrideRatings(Fake))
                {
                    ratings.Start(new[] { set });
                    ratings.SetOd(7.0);
                    WaitFor(() => Rated(ratings, set), "the pass");
                    ratings.RateNow(set.Difficulties[0]);
                    ratings.SetOd(8.0);
                    ratings.RateNow(set.Difficulties[1]);
                }

                Assert.That(Directory.GetFileSystemEntries(work), Is.Empty, "no cache file, temporary file or folder in the working directory");
                Assert.That(Directory.GetFiles(folder), Is.Empty, "nor beside the test's own folder");
            }
            finally
            {
                Directory.SetCurrentDirectory(before);
            }
        }

        [Test]
        public void RateNowRatesOnTheCallingThread()
        {
            using var ratings = new OdOverrideRatings(Fake);
            var set = Library("a");
            ratings.SetOd(7.0);

            var known = ratings.RateNow(set.Difficulties[0]);

            Assert.That(known!.RatingAt(1.0)!.Sr, Is.EqualTo(Expected(set.Difficulties[0], 7.0)).Within(1e-12));
            Assert.That(ratings.TryGet(set.Difficulties[0], out _), Is.True);
        }

        // ---- what song select shows -------------------------------------------------------------------------------

        private (RatingCache Base, OdOverrideRatings Overrides, ShownRatings Shown) OpenShown(bool persist = false)
        {
            var cache = new RatingCache(Path.Combine(folder, "ratings.json"), persist: persist, rater: d => Fake(d, 100));
            var overrides = new OdOverrideRatings(Fake);
            return (cache, overrides, new ShownRatings(cache, overrides));
        }

        [Test]
        public void AnActiveOverrideShowsItsStarsAndPendingUntilARatingArrives()
        {
            var (cache, overrides, shown) = OpenShown();
            using var ownedCache = cache;
            using var ownedOverrides = overrides;
            var set = Library("a");
            var difficulty = set.Difficulties[0];
            cache.RateNow(difficulty);
            shown.Official = true;
            Assert.That(shown.Of(difficulty), Is.EqualTo(ShownRating.Rated(RatingKind.Official, Expected(difficulty, 100))), "no override: the chart's own stars");

            shown.OdOverride = 8.0;

            Assert.That(shown.Of(difficulty), Is.EqualTo(ShownRating.Pending(RatingKind.Official)), "not rated at the override yet");
            overrides.RateNow(difficulty);
            Assert.That(shown.Of(difficulty), Is.EqualTo(ShownRating.Rated(RatingKind.Official, Expected(difficulty, 8.0))));

            shown.Rate = 1.5;
            Assert.That(shown.Of(difficulty), Is.EqualTo(ShownRating.Rated(RatingKind.Official, Expected(difficulty, 8.0, 1.5))), "the speed still applies");
        }

        [Test]
        public void ClearingTheOverrideShowsTheChartsOwnStarsAgain()
        {
            var (cache, overrides, shown) = OpenShown();
            using var ownedCache = cache;
            using var ownedOverrides = overrides;
            var difficulty = Library("a").Difficulties[0];
            cache.RateNow(difficulty);
            shown.Official = true;
            shown.OdOverride = 8.0;
            overrides.RateNow(difficulty);

            shown.OdOverride = null;

            Assert.That(shown.Of(difficulty), Is.EqualTo(ShownRating.Rated(RatingKind.Official, Expected(difficulty, 100))));
            Assert.That(shown.OdOverride, Is.Null);
        }

        [Test]
        public void TheRhythmRatingIgnoresTheOverride()
        {
            var difficulty = Library("a").Difficulties[0];
            var rr = new ChartRatings { At = { new RateRating { Rate = 1.0, Rr = 21.0, RrStatus = RatingStatus.Rated, Sr = 2.0 } } };
            using var cache = new RatingCache(Path.Combine(folder, "rr.json"), persist: false, rater: _ => rr);
            using var overrides = new OdOverrideRatings(Fake);
            var shown = new ShownRatings(cache, overrides);
            cache.RateNow(difficulty);

            shown.OdOverride = 8.0;
            overrides.RateNow(difficulty);

            Assert.That(shown.Official, Is.False);
            Assert.That(shown.Of(difficulty), Is.EqualTo(ShownRating.Rated(RatingKind.Rhythm, 21.0)));
        }

        [Test]
        public void ARatingSearchSeesTheStarsAtTheOverride()
        {
            var (cache, overrides, shown) = OpenShown();
            using var ownedCache = cache;
            using var ownedOverrides = overrides;
            var difficulty = Library("a").Difficulties[0];
            cache.RateNow(difficulty);
            shown.Official = true;
            shown.OdOverride = 4.0;
            overrides.RateNow(difficulty);

            Assert.That(shown.Of(difficulty).SearchValue, Is.EqualTo(ShownRating.Hundredths(Expected(difficulty, 4.0))));
        }

        [Test]
        public void NoValueOfAnOverrideIsEverWrittenToTheRatingsFile()
        {
            var (cache, overrides, shown) = OpenShown(persist: true);
            using var ownedOverrides = overrides;
            var set = Library("a", "bb");
            foreach (var difficulty in set.Difficulties) cache.RateNow(difficulty);
            cache.Save();
            string path = Path.Combine(folder, "ratings.json");
            string before = File.ReadAllText(path);

            shown.Official = true;
            shown.OdOverride = 8.0;
            foreach (var difficulty in set.Difficulties) overrides.RateNow(difficulty);
            shown.OdOverride = 9.0;
            foreach (var difficulty in set.Difficulties) overrides.RateNow(difficulty);
            cache.Save();
            cache.Dispose();

            Assert.That(File.ReadAllText(path), Is.EqualTo(before));
            Assert.That(Directory.GetFiles(folder), Is.EqualTo(new[] { path }), "no second file is written");
        }
    }
}
