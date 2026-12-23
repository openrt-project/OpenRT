using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ProfileInsightsTests
    {
        private static DateTime Utc(int month, int day) => new(2026, month, day, 12, 0, 0, DateTimeKind.Utc);

        private static ProfilePlay Play(long id, string chart, DateTime at, double? rating, double accuracy, double? difficulty) => new()
        {
            Id = id,
            ChartHash = chart,
            Title = chart,
            Rating = rating,
            Accuracy = accuracy,
            AccuracyE5 = (long)(accuracy * 100_000),
            Difficulty = difficulty,
            PlayedUtc = at
        };

        // Chart A twice (10, then 12), chart B once (8), and an unrated play of chart C that the library does not rate.
        private static readonly ProfilePlay[] Few =
        {
            Play(1, "A", Utc(11, 1), 10.0, 95.0, 5.0),
            Play(2, "B", Utc(11, 2), 8.0, 90.0, 8.0),
            Play(3, "A", Utc(11, 3), 12.0, 97.0, 5.0),
            Play(4, "C", Utc(12, 1), null, 80.0, null)
        };

        private static ProfileInsights Build(IReadOnlyList<ProfilePlay> plays, ProfilePeriod period, ProfileMeasure measure = ProfileMeasure.Rating) =>
            ProfileInsights.Build(plays, new ProfileFilter(period), measure, new DateOnly(2026, 12, 2), TimeZoneInfo.Utc);

        [Test]
        public void TheRatingAfterEachDayIsTheMeanOfTheBestOfEveryChart()
        {
            var all = Build(Few, ProfilePeriod.All);

            Assert.That(all.Over, Has.Count.EqualTo(32));
            Assert.That(all.Over.Take(3).Select(p => p.Value), Is.EqualTo(new[] { 10.0, 9.0, 10.0 }));
            Assert.That((all.Over[^1].Day, all.Over[^1].Value), Is.EqualTo((new DateOnly(2026, 12, 2), 10.0)));
            // 30 days before, on the 2nd of November, the rating was 9.
            Assert.That(all.RatingChange, Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void ThePeriodBoundsTheLineAndTheDots()
        {
            var month = Build(Few, ProfilePeriod.Month);

            Assert.That((month.Over[0].Day, month.Over.Count), Is.EqualTo((new DateOnly(2026, 11, 3), 30)));
            Assert.That(month.Over.Select(p => p.Value).Distinct(), Is.EqualTo(new[] { 10.0 }));
            Assert.That(month.Dots.Select(d => d.Play.Id), Is.EqualTo(new long[] { 3 }));
            Assert.That(Build(Few, ProfilePeriod.All).Dots.Select(d => (d.Play.Id, d.Counts)),
                Is.EqualTo(new[] { (1L, false), (3L, true), (2L, true) }));
        }

        [Test]
        public void OnlyTheTwentyBestChartsCount()
        {
            var plays = Enumerable.Range(1, 21).Select(i => Play(i, $"chart {i}", Utc(12, 1), i, 90.0 + i * 0.1, i)).ToList();

            var built = Build(plays, ProfilePeriod.All);

            Assert.That(built.Over[^1].Value, Is.EqualTo(11.5).Within(1e-9), "the mean of 2 to 21");
            Assert.That(built.Dots.Where(d => !d.Counts).Select(d => d.Play.Id), Is.EqualTo(new long[] { 1 }));
        }

        // Today is the 2nd of December: the play of the 1st falls in the week from the 26th of November, those of the 1st to
        // the 3rd of November in the week from the 29th of October.
        [Test]
        public void TheWeeklyGraphsAverageEachWeekCountedBackFromToday()
        {
            var plays = Few.Select((p, i) => p with { TimingMs = i == 3 ? null : -4.0 + i * 3.0 }).ToArray();

            var accuracy = Build(plays, ProfilePeriod.All, ProfileMeasure.Accuracy).Over;
            var timing = Build(plays, ProfilePeriod.All, ProfileMeasure.Timing).Over;
            var count = Build(plays, ProfilePeriod.All, ProfileMeasure.Plays).Over;

            Assert.That(accuracy.Select(p => (p.Day, p.Value)), Is.EqualTo(new[]
            {
                (new DateOnly(2026, 10, 29), (95.0 + 90.0 + 97.0) / 3.0),
                (new DateOnly(2026, 11, 26), 80.0)
            }));
            Assert.That(timing.Select(p => p.Value), Is.EqualTo(new[] { -1.0 }), "the week of the unmeasured play has no point");
            Assert.That(count.Select(p => p.Value), Is.EqualTo(new[] { 3.0, 0.0, 0.0, 0.0, 1.0 }));
        }

        [Test]
        public void DaysCombosAndTimeAreCountedOverEveryPlay()
        {
            var plays = new[]
            {
                Play(1, "A", Utc(11, 1), 10.0, 95.0, 5.0) with { Seconds = 100.0 },
                Play(2, "B", Utc(11, 1), 8.0, 90.0, 8.0) with { Misses = 3 },
                Play(3, "A", Utc(12, 1), 12.0, 97.0, 5.0) with { Seconds = 50.0 }
            };

            var built = Build(plays, ProfilePeriod.Month);

            Assert.That(built.Days.OrderBy(d => d.Key).Select(d => (d.Key.Month, d.Value)), Is.EqualTo(new[] { (11, 2), (12, 1) }));
            Assert.That((built.FullCombos, built.SecondsPlayed), Is.EqualTo((2, (double?)150.0)));
            Assert.That(Build(Few, ProfilePeriod.All).SecondsPlayed, Is.Null, "no chart's length is known");
        }

        [Test]
        public void TheCalendarStartsOnAMondayTwentyEightWeeksBack()
        {
            var today = new DateOnly(2026, 12, 23);
            var first = ProfileView.FirstDay(today);

            Assert.That((first.DayOfWeek, (today.DayNumber - first.DayNumber) / 7), Is.EqualTo((DayOfWeek.Monday, 27)));
            Assert.That(ProfileView.DayAt(new System.Numerics.Vector2(1351f, 657f), today), Is.EqualTo(first));
            Assert.That(ProfileView.DayAt(new System.Numerics.Vector2(1340f, 657f), today), Is.Null);
        }

        private static readonly ProfilePlay[] Listing =
        {
            Play(1, "Alpha", Utc(11, 1), 10.0, 95.0, 5.0) with { Grade = "S", Misses = 0, TimingMs = -6.0, Rate = 1.1, Mods = "MR" },
            Play(2, "Bravo", Utc(11, 2), 8.0, 99.0, 8.0) with { Grade = "SS", Misses = 2, TimingMs = 1.0 },
            Play(3, "Charlie", Utc(11, 3), null, 80.0, null) with { Grade = "B", Misses = 9, Level = "Hard" }
        };

        private static long[] Listed(ProfileListing listing, ProfileFilter? filter = null) =>
            ProfileInsights.Build(Listing, filter ?? new ProfileFilter(ProfilePeriod.All), ProfileMeasure.Rating,
                new DateOnly(2026, 12, 2), TimeZoneInfo.Utc, listing).Listed.Select(p => p.Id).ToArray();

        [TestCase(ProfileSort.Date, false, new long[] { 3, 2, 1 })]
        [TestCase(ProfileSort.Rating, false, new long[] { 1, 2, 3 })]
        [TestCase(ProfileSort.Accuracy, false, new long[] { 2, 1, 3 })]
        [TestCase(ProfileSort.Difficulty, false, new long[] { 2, 1, 3 })]
        [TestCase(ProfileSort.Title, true, new long[] { 1, 2, 3 })]
        [TestCase(ProfileSort.Grade, false, new long[] { 2, 1, 3 })]
        [TestCase(ProfileSort.Speed, false, new long[] { 1, 3, 2 })]
        [TestCase(ProfileSort.Misses, true, new long[] { 1, 2, 3 })]
        [TestCase(ProfileSort.Timing, true, new long[] { 2, 1, 3 })]
        public void TheListIsOrderedByTheColumnChosen(ProfileSort sort, bool ascending, long[] expected) =>
            Assert.That(Listed(new ProfileListing(sort, ascending, false, "")), Is.EqualTo(expected));

        [Test]
        public void TheListIsSearchedAndFiltered()
        {
            var listing = ProfileListing.Default with { Sort = ProfileSort.Date };

            Assert.That(Listed(listing with { Query = "char HARD" }), Is.EqualTo(new long[] { 3 }));
            Assert.That(Listed(listing, new ProfileFilter(ProfilePeriod.All, Grade: "S")), Is.EqualTo(new long[] { 1 }));
            Assert.That(Listed(listing, new ProfileFilter(ProfilePeriod.All, RatePermille: 1100)), Is.EqualTo(new long[] { 1 }));
            Assert.That(Listed(listing, new ProfileFilter(ProfilePeriod.All, Mods: "")), Is.EqualTo(new long[] { 3, 2 }));
            var built = ProfileInsights.Build(Listing, new ProfileFilter(ProfilePeriod.All), ProfileMeasure.Rating,
                new DateOnly(2026, 12, 2), TimeZoneInfo.Utc);
            Assert.That((string.Join(",", built.Grades), string.Join(",", built.Rates), string.Join(",", built.ModSets)),
                Is.EqualTo(("SS,S,B", "1000,1100", ",MR")));
        }

        // What opening costs the update thread, which starts the reads and takes a key while they run elsewhere.
        [Test, Explicit("a speed claim, for a quiet machine"), Category("Performance")]
        public async Task TenThousandPlaysOpenWithoutAWait()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-profile-speed-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using var database = OpenRtDatabase.Open(root, writable: true);
                var store = new PlayStore(database);
                // All within the 90 days the page opens on.
                var start = DateTime.UtcNow.AddDays(-80);
                await store.UpsertBatchAsync(Enumerable.Range(0, 10_000).Select(i => new PlayRecord
                {
                    ReplayPath = $"Replays/{i}.ortr",
                    ChartHash = $"chart {i % 700}",
                    ChartName = $"Invented Song {i % 700} [Hard]",
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    PlayedAtUtc = start.AddMinutes(i * 11).ToString("O"),
                    Accuracy = 90.0 + i % 100 / 10.0,
                    AccuracyE5 = 9_000_000 + i % 100 * 10_000,
                    Grade = "A",
                    RhythmScore = 5.0 + i % 1000 / 100.0,
                    MeanErrorMs = i % 9 - 4.0,
                    Miss = i % 3
                }).ToList());
                var service = new ProfileSummaryService(store);
                using var screen = new ProfileScreen(new ProfileScreenEnvironment
                {
                    LoadSummary = service.GetModeSummaryAsync,
                    LoadHistory = service.GetHistoryAsync,
                    LoadModeTabs = token => Task.Run(() => service.GetModeTabs(), token)
                });
                // Once first, so that the measure is not of the code being compiled.
                screen.Open(KeymodeKey.Vsrg(4));
                await screen.ActiveLoadTask;
                screen.Close();

                var update = System.Diagnostics.Stopwatch.StartNew();
                screen.Open(KeymodeKey.Vsrg(4));
                double opening = update.Elapsed.TotalMilliseconds;
                await screen.ActiveLoadTask;
                double ready = update.Elapsed.TotalMilliseconds;
                screen.HandleKey(Veldrid.Key.Tab, Veldrid.ModifierKeys.Shift);
                update.Restart();
                screen.HandleKey(Veldrid.Key.Down, Veldrid.ModifierKeys.None);
                double key = update.Elapsed.TotalMilliseconds;

                TestContext.Progress.WriteLine($"[INFO] 10,000 plays: open {opening:0.00} ms on the update thread, a key {key:0.00} ms, "
                    + $"all shown after {ready:0} ms");
                Assert.That((screen.Summary!.TotalPlays, screen.Shown!.Listed.Count), Is.EqualTo((10_000L, 700)));
                Assert.That(opening, Is.LessThan(100.0));
                Assert.That(key, Is.LessThan(100.0));
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void NoPlaysShowNothing()
        {
            var built = Build(Array.Empty<ProfilePlay>(), ProfilePeriod.All);

            Assert.That((built.Over.Count, built.Dots.Count, built.RatingChange), Is.EqualTo((0, 0, (double?)null)));
        }

        [Test]
        public void ADayEndsAtTheMidnightOfTheZone()
        {
            var east = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(13), "east", "east");

            Assert.That(ProfileInsights.DayOf(Utc(11, 1), east), Is.EqualTo(new DateOnly(2026, 11, 2)));
        }

        [Test]
        public async Task TheHistoryIsEveryPlayOfTheModeInTheOrderPlayed()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-profile-history-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using var database = OpenRtDatabase.Open(root, writable: true);
                var store = new PlayStore(database);
                PlayRecord Record(string path, string hash, int keys, string at, double? rhythm, double? pp) => new()
                {
                    ReplayPath = path,
                    ChartHash = hash,
                    ChartName = "Saved Song [Hard]",
                    Mode = GameMode.Vsrg,
                    KeyCount = keys,
                    PlayedAtUtc = at,
                    Accuracy = 95.5,
                    AccuracyE5 = 9_550_000,
                    Grade = "S",
                    RhythmScore = rhythm,
                    Pp = pp
                };
                await store.UpsertBatchAsync(new[]
                {
                    Record("b.ortr", "old-name", 4, "2026-11-02T10:00:00Z", null, 7.5),
                    Record("a.ortr", "gone", 4, "2026-11-01T10:00:00Z", 6.0, null),
                    Record("c.ortr", "other-mode", 7, "2026-11-01T10:00:00Z", 9.0, null)
                });
                var service = new ProfileSummaryService(store,
                    earlierChartHashes: () => new Dictionary<string, string> { ["old-name"] = "new-name" },
                    chartLookup: () => (hash, rate) => hash == "new-name" ? new ProfileChartInfo("Library Song", "Another", 4.5 * rate) : null);

                var history = await service.GetHistoryAsync(KeymodeKey.Vsrg(4));

                Assert.That(history.Select(p => (p.ReplayPath, p.Title, p.Level, p.Difficulty, p.Rating, p.ChartHash)), Is.EqualTo(new[]
                {
                    ("a.ortr", "Saved Song [Hard]", "", (double?)null, (double?)6.0, "gone"),
                    ("b.ortr", "Library Song", "Another", (double?)4.5, (double?)7.5, "new-name")
                }));
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(root, true);
            }
        }
    }
}
