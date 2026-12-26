using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ProfileSummaryServiceTests
    {
        private static readonly DateTimeOffset FixedNow = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

        private string tempRoot = "";
        private OpenRtDatabase db = null!;
        private PlayStore playStore = null!;

        [SetUp]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "openrt-profile-svc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            db = OpenRtDatabase.Open(tempRoot, writable: true);
            playStore = new PlayStore(db);
        }

        [TearDown]
        public void TearDown()
        {
            db.Dispose();
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }

        [Test]
        public async Task PartitionsPlaysStrictlyByModeKeyCountAndScratchMask()
        {
            var typing = KeymodeKey.Typing;
            var fourK = KeymodeKey.Vsrg(4);
            var sevenK = KeymodeKey.Vsrg(7);
            var sevenPlusOne = KeymodeKey.Vsrg(8, 1UL);
            var eightK = KeymodeKey.Vsrg(8, 0UL);

            await playStore.UpsertBatchAsync(new[]
            {
                MakePlay("t1.ortr", "hash-t1", typing, "Typing Song", 99.0, 21.5, null, "SS"),
                MakePlay("4k1.ortr", "hash-4k1", fourK, "Four Key Alpha", 97.5, 14.0, null, "S"),
                MakePlay("4k2.ortr", "hash-4k2", fourK, "Four Key Beta", 95.5, 16.0, null, "A"),
                MakePlay("7k1.ortr", "hash-7k1", sevenK, "Seven Key Gamma", 94.0, 18.2, null, "A"),
                MakePlay("7k1s.ortr", "hash-7k1s", sevenPlusOne, "Turntable Delta", 96.2, 19.4, null, "S"),
                MakePlay("8k1.ortr", "hash-8k1", eightK, "Eight Key Plain", 92.0, 12.1, null, "B")
            });

            var service = new ProfileSummaryService(playStore, clock: () => FixedNow, splitByLayout: () => true);

            var sTyping = service.GetModeSummary(typing);
            Assert.That(sTyping.TotalPlays, Is.EqualTo(1));
            Assert.That(sTyping.OverallRating, Is.EqualTo(21.5).Within(1e-6));
            Assert.That(sTyping.TopPlays.Select(p => p.ChartHash), Is.EqualTo(new[] { "hash-t1" }));

            var s4k = service.GetModeSummary(fourK);
            Assert.That(s4k.TotalPlays, Is.EqualTo(2));
            Assert.That(s4k.OverallRating, Is.EqualTo(15.0).Within(1e-6));
            Assert.That(s4k.AverageAccuracy, Is.EqualTo(96.5).Within(1e-6));
            Assert.That(s4k.BestAccuracy, Is.EqualTo(97.5).Within(1e-6));
            Assert.That(s4k.TopPlays.Select(p => p.ChartHash), Is.EqualTo(new[] { "hash-4k2", "hash-4k1" }));

            var s7kPlus1 = service.GetModeSummary(sevenPlusOne);
            Assert.That(s7kPlus1.TotalPlays, Is.EqualTo(1));
            Assert.That(s7kPlus1.OverallRating, Is.EqualTo(19.4).Within(1e-6));
            Assert.That(s7kPlus1.TopPlays[0].ChartTitle, Is.EqualTo("Turntable Delta"));

            var s8k = service.GetModeSummary(eightK);
            Assert.That(s8k.TotalPlays, Is.EqualTo(1));
            Assert.That(s8k.OverallRating, Is.EqualTo(12.1).Within(1e-6));
            Assert.That(s8k.TopPlays[0].ChartTitle, Is.EqualTo("Eight Key Plain"));
        }

        [Test]
        public async Task DeduplicatesTop20DistinctChartsUsingBestPerformanceRating()
        {
            var fourK = KeymodeKey.Vsrg(4);
            var batch = new List<PlayRecord>();
            for (int i = 1; i <= 25; i++)
            {
                batch.Add(MakePlay(
                    $"chart-{i:D2}-a.ortr",
                    $"hash-{i:D2}",
                    fourK,
                    $"Chart {i:D2}",
                    accuracy: 95.0 + (i % 5) * 0.5,
                    rhythmScore: 10.0 + i,
                    pp: null,
                    grade: "S"));
            }

            // Duplicate plays on chart 25: one worse, one better via pp fallback (rhythmScore = null).
            batch.Add(MakePlay("chart-25-low.ortr", "hash-25", fourK, "Chart 25", 91.0, 20.0, null, "B"));
            batch.Add(MakePlay("chart-25-best.ortr", "hash-25", fourK, "Chart 25", 99.4, 40.0, null, "SS"));
            batch.Add(MakePlay("chart-10-low.ortr", "hash-10", fourK, "Chart 10", 88.0, 11.0, null, "C"));

            await playStore.UpsertBatchAsync(batch);

            var service = new ProfileSummaryService(playStore, clock: () => FixedNow);
            var summary = service.GetModeSummary(fourK);

            Assert.That(summary.TotalPlays, Is.EqualTo(28));
            Assert.That(summary.TopPlays, Has.Count.EqualTo(20));
            Assert.That(summary.TopPlays.Select(p => p.ChartHash).Distinct().Count(), Is.EqualTo(20));
            Assert.That(summary.TopPlays[0].ChartHash, Is.EqualTo("hash-25"));
            Assert.That(summary.TopPlays[0].PerformanceRating, Is.EqualTo(40.0).Within(1e-6));
            Assert.That(summary.TopPlays[0].Rank, Is.EqualTo(1));
            Assert.That(summary.TopPlays[19].Rank, Is.EqualTo(20));

            // Top 20 distinct ratings are: 40.0 (chart 25) + charts 24 down to 6 (34, 33, ..., 16).
            double expectedAvg = (40.0 + Enumerable.Range(6, 19).Sum(i => 10.0 + i)) / 20.0;
            Assert.That(summary.OverallRating, Is.EqualTo(expectedAvg).Within(1e-6));
        }

        [Test]
        public async Task AggregatesWeightedSkillsetBarsForNonScratchScratchAndTypingModes()
        {
            var fourK = KeymodeKey.Vsrg(4);
            var sevenPlusOne = KeymodeKey.Vsrg(8, 1UL);
            var typing = KeymodeKey.Typing;

            await playStore.UpsertBatchAsync(new[]
            {
                MakePlay("4k-top1.ortr", "h1", fourK, "Stream Map", 98.0, 20.0, null, "S"),
                MakePlay("4k-top2.ortr", "h2", fourK, "Jack Map", 96.0, 15.0, null, "A"),
                MakePlay("7k1-top1.ortr", "h3", sevenPlusOne, "Scratch Map", 97.0, 22.0, null, "S"),
                MakePlay("typ-top1.ortr", "h4", typing, "Typing Map", 99.0, 18.0, null, "SS")
            });

            var provider = new StubSkillsetProvider(new Dictionary<string, IReadOnlyList<ProfileSkillsetValue>>
            {
                ["h1"] = new[]
                {
                    new ProfileSkillsetValue("Stream", 20.0),
                    new ProfileSkillsetValue("Jumpstream", 16.0),
                    new ProfileSkillsetValue("JackSpeed", 10.0),
                    new ProfileSkillsetValue("Scratch", 99.0) // Must be excluded for non-scratch 4K.
                },
                ["h2"] = new[]
                {
                    new ProfileSkillsetValue("Stream", 10.0),
                    new ProfileSkillsetValue("Jumpstream", 12.0),
                    new ProfileSkillsetValue("Jack", 18.0)
                },
                ["h3"] = new[]
                {
                    new ProfileSkillsetValue("Stream", 18.0),
                    new ProfileSkillsetValue("Scratch", 24.0)
                }
            });

            var service = new ProfileSummaryService(playStore, provider, clock: () => FixedNow);

            var s4k = service.GetModeSummary(fourK);
            Assert.That(s4k.Skillsets.Select(b => b.Label), Is.EqualTo(ProfileSkillsetLabels.VsrgNonScratch));
            double expectedStream = (20.0 * 1.0 + 10.0 * 0.90) / (1.0 + 0.90);
            double expectedJack = (10.0 * 1.0 + 18.0 * 0.90) / (1.0 + 0.90);
            Assert.That(s4k.Skillsets.First(b => b.Label == "Stream").Value, Is.EqualTo(expectedStream).Within(1e-6));
            Assert.That(s4k.Skillsets.First(b => b.Label == "Jack").Value, Is.EqualTo(expectedJack).Within(1e-6));
            Assert.That(s4k.Skillsets.First(b => b.Label == "Stream").FillFraction, Is.EqualTo(1.0).Within(1e-6));
            Assert.That(s4k.Skillsets.All(b => b.FillFraction is >= 0.0 and <= 1.0), Is.True);

            var s7k1 = service.GetModeSummary(sevenPlusOne);
            Assert.That(s7k1.Skillsets.Select(b => b.Label), Is.EqualTo(ProfileSkillsetLabels.VsrgScratch));
            Assert.That(s7k1.Skillsets.First(b => b.Label == "Scratch").Value, Is.EqualTo(24.0).Within(1e-6));

            var sTyping = service.GetModeSummary(typing);
            Assert.That(sTyping.Skillsets, Is.Empty);
            Assert.That(sTyping.OverallRating, Is.EqualTo(18.0).Within(1e-6));
        }

        [Test]
        public async Task EmptyModeReturnsCalmZeroSummaryAndUnratedLabel()
        {
            await playStore.UpsertAsync(MakePlay("only-4k.ortr", "h-4k", KeymodeKey.Vsrg(4), "Only 4K", 97.0, 15.0, null, "S"));

            var service = new ProfileSummaryService(playStore, clock: () => FixedNow);
            var empty7k = service.GetModeSummary(KeymodeKey.Vsrg(7));
            var empty7k1 = service.GetModeSummary(KeymodeKey.Vsrg(8, 1UL));
            var emptyTyping = service.GetModeSummary(KeymodeKey.Typing);

            Assert.That(empty7k.TotalPlays, Is.EqualTo(0));
            Assert.That(empty7k.HasPlays, Is.False);
            Assert.That(empty7k.OverallRating, Is.Null);
            Assert.That(empty7k.FormattedOverallRating, Is.EqualTo(Texts.Common.RatingMissing()));
            Assert.That(empty7k.AverageAccuracy, Is.Null);
            Assert.That(empty7k.BestAccuracy, Is.Null);
            Assert.That(empty7k.TopPlays, Is.Empty);
            Assert.That(empty7k.Skillsets, Has.Count.EqualTo(7));
            Assert.That(empty7k.Skillsets.All(b => b.Value == 0.0 && b.FillFraction == 0.0), Is.True);

            Assert.That(empty7k1.Skillsets, Has.Count.EqualTo(8));
            Assert.That(emptyTyping.Skillsets, Is.Empty);
        }

        [Test]
        public async Task GetModeTabsIncludesCoreInstalledAndPlayedKeymodesInOrder()
        {
            var fivePlusOne = KeymodeKey.Vsrg(6, 1UL);
            var sixK = KeymodeKey.Vsrg(6);
            await playStore.UpsertAsync(MakePlay("5k1.ortr", "h-5k1", fivePlusOne, "Scratch Five", 95.0, 14.0, null, "A"));

            var service = new ProfileSummaryService(playStore, clock: () => FixedNow, splitByLayout: () => true);
            var tabs = service.GetModeTabs(installedKeymodes: new[] { sixK });

            Assert.That(tabs.Select(t => t.Label), Is.EqualTo(new[]
            {
                Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeysScratch(5, 1),
                Texts.Common.ModeKeys(6), Texts.Common.ModeKeys(7), Texts.Common.ModeKeysScratch(7, 1)
            }));
            Assert.That(tabs.First(t => t.Keymode == fivePlusOne).PlayCount, Is.EqualTo(1));
            Assert.That(tabs.First(t => t.Keymode == sixK).PlayCount, Is.EqualTo(0));
        }

        [Test]
        public async Task LayoutsOfANumberOfLanesAreOneModeUnlessEachIsRatedOnItsOwn()
        {
            var sevenAndScratch = KeymodeKey.Vsrg(8, 1UL);
            var eight = KeymodeKey.Vsrg(8);
            var fourDouble = KeymodeKey.Double(8);
            await playStore.UpsertBatchAsync(new[]
            {
                MakePlay("a.ortr", "h-a", sevenAndScratch, "A", 97.0, 20.0, null, "S"),
                MakePlay("b.ortr", "h-b", eight, "B", 95.0, 14.0, null, "A"),
                MakePlay("c.ortr", "h-c", fourDouble, "C", 93.0, 11.0, null, "A")
            });
            var together = new ProfileSummaryService(playStore, groupOf: keymode => keymode.KeyCount == 8 ? eight : keymode);
            var apart = new ProfileSummaryService(playStore, splitByLayout: () => true);
            var none = new Dictionary<string, string>();

            var all = together.GetModeSummary(eight);
            Assert.That((all.TotalPlays, all.TopPlays.Count), Is.EqualTo((3L, 3)));
            Assert.That(all.OverallRating, Is.EqualTo(15.0).Within(1e-9));
            Assert.That(together.GetHistory(sevenAndScratch), Has.Count.EqualTo(3), "asked by any layout of the lanes");
            Assert.That(Game.ReadModeRating(playStore, sevenAndScratch, none), Is.EqualTo(15.0).Within(1e-9));
            Assert.That(together.GetModeTabs(new[] { sevenAndScratch, fourDouble })
                .Where(tab => tab.Keymode.KeyCount == 8).Select(tab => (tab.Keymode, tab.PlayCount)), Is.EqualTo(new[] { (eight, 3L) }));

            Assert.That((apart.GetModeSummary(eight).TotalPlays, apart.GetModeSummary(eight).OverallRating), Is.EqualTo((1L, (double?)14.0)));
            Assert.That(apart.GetHistory(sevenAndScratch), Has.Count.EqualTo(1));
            Assert.That(Game.ReadModeRating(playStore, sevenAndScratch, none, splitByLayout: true), Is.EqualTo(20.0).Within(1e-9));
            Assert.That(apart.GetModeTabs().Where(tab => tab.Keymode.KeyCount == 8).Select(tab => (tab.Keymode, tab.PlayCount)),
                Is.EqualTo(new[] { (sevenAndScratch, 1L), (eight, 1L), (fourDouble, 1L) }));
        }

        [Test]
        public async Task LayoutsCountedTogetherShowTheScratchSkillOfAChartThatHasOne()
        {
            var eight = KeymodeKey.Vsrg(8);
            await playStore.UpsertBatchAsync(new[]
            {
                MakePlay("a.ortr", "h-a", KeymodeKey.Vsrg(8, 1UL), "A", 97.0, 20.0, null, "S"),
                MakePlay("b.ortr", "h-b", eight, "B", 95.0, 14.0, null, "A")
            });
            var provider = new StubSkillsetProvider(new Dictionary<string, IReadOnlyList<ProfileSkillsetValue>>
            {
                ["h-a"] = new[] { new ProfileSkillsetValue("Scratch", 24.0) },
                ["h-b"] = new[] { new ProfileSkillsetValue("Stream", 10.0) }
            });

            var together = new ProfileSummaryService(playStore, provider).GetModeSummary(eight);
            var apart = new ProfileSummaryService(playStore, provider, splitByLayout: () => true).GetModeSummary(eight);

            Assert.That(together.Skillsets.Select(bar => bar.Label), Is.EqualTo(ProfileSkillsetLabels.VsrgScratch));
            Assert.That(apart.Skillsets.Select(bar => bar.Label), Is.EqualTo(ProfileSkillsetLabels.VsrgNonScratch));
        }

        [Test]
        public async Task APlayThatSaysItsLanesFormOneBlockCountsForThatLayout()
        {
            var eight = KeymodeKey.Vsrg(8);
            await playStore.UpsertAsync(MakePlay("one.ortr", "h-one", eight, "One Block", 95.0, 14.0, null, "A") with { Halves = 1 });

            var summary = new ProfileSummaryService(playStore).GetModeSummary(eight);

            Assert.That(summary.TotalPlays, Is.EqualTo(1));
        }

        [Test]
        public void PropagatesInvalidKeymodeCancellationAndDatabaseErrors()
        {
            var service = new ProfileSummaryService(playStore, clock: () => FixedNow);
            var invalid = new KeymodeKey(GameMode.Vsrg, 0, 0UL);

            var argEx = Assert.Throws<ArgumentException>(() => service.GetModeSummary(invalid));
            Assert.That(argEx!.Message, Does.Contain("ERR_PROFILE_KEYMODE_INVALID"));

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => service.GetModeSummary(KeymodeKey.Vsrg(4), cts.Token));

            db.Dispose();
            Assert.Throws<ObjectDisposedException>(() => service.GetModeSummary(KeymodeKey.Vsrg(4)));
        }

        [Test]
        public async Task AccuracyAndGradeAreThoseAtR7AndAPlayWithoutThemShowsNone()
        {
            var fourK = KeymodeKey.Vsrg(4);
            await playStore.UpsertAsync(MakePlay("judged.ortr", "h-judged", fourK, "Judged", 95.0, 14.0, null, "A"));
            // A play whose chart is missing: it has its values as played and none at R7.
            await playStore.UpsertAsync(MakePlay("waiting.ortr", "h-waiting", fourK, "Waiting", 99.0, null, null, "SS") with
            {
                R7Version = 0, R7Grade = "", R7Accuracy = 99.9, R7AccuracyE5 = 9_990_000, Accuracy = 99.8, Grade = "SS"
            });

            var summary = new ProfileSummaryService(playStore, clock: () => FixedNow).GetModeSummary(fourK);

            Assert.That((summary.TotalPlays, summary.AverageAccuracy, summary.BestAccuracy), Is.EqualTo((2L, (double?)95.0, (double?)95.0)));
            Assert.That(
                summary.TopPlays.Select(p => (p.ChartHash, p.Grade, p.FormattedAccuracy)),
                Is.EqualTo(new[] { ("h-judged", "A", Texts.Common.PercentValue("95.00")), ("h-waiting", "-", "--") }));
        }

        // A play whose chart is missing: it has its result as played and none at R7.
        private static PlayRecord Unjudged(string replayPath, string chartHash) =>
            MakePlay(replayPath, chartHash, KeymodeKey.Vsrg(4), "Waiting", 99.0, null, null, "SS") with
            {
                R7Version = 0, R7Grade = "", R7Accuracy = 0.0, R7AccuracyE5 = 0,
                Accuracy = 99.9, AccuracyE5 = 9_990_000, Grade = "SS", MaxCombo = 512
            };

        [Test]
        public async Task APlayNotJudgedYetReadsTheSameInSongSelectAndOnThePage()
        {
            await playStore.UpsertAsync(Unjudged("waiting.ortr", "h-waiting"));

            var page = new ProfileSummaryService(playStore, clock: () => FixedNow).GetHistory(KeymodeKey.Vsrg(4)).Single();
            var record = playStore.GetByReplayPath("waiting.ortr")!;

            Assert.That((page.Grade, page.Accuracy), Is.EqualTo(("-", (double?)null)));
            foreach (bool r7 in new[] { false, true })
            {
                var row = Game.ProjectScoreRow(record, r7, FixedNow);
                Assert.That((row.Grade, row.Score, double.IsNaN(row.Accuracy)), Is.EqualTo((page.Grade, 0L, page.Accuracy == null)),
                    $"song select, with its R7 switch {(r7 ? "on" : "off")}");
                Assert.That(PreviewScreens.ComboText(row.MaxCombo), Is.EqualTo("-"), "the combo is part of the result");
            }
        }

        [Test]
        public async Task APlayNotJudgedYetRanksBelowEveryJudgedPlayOfItsChart()
        {
            var fourK = KeymodeKey.Vsrg(4);
            await playStore.UpsertAsync(Unjudged("waiting.ortr", "h-one"));
            await playStore.UpsertAsync(MakePlay("judged.ortr", "h-one", fourK, "Judged", 60.0, 3.0, null, "D"));

            Assert.That(playStore.GetTopPlaysForChart("h-one").Select(p => p.ReplayPath),
                Is.EqualTo(new[] { "judged.ortr", "waiting.ortr" }));
        }

        [Test]
        public async Task APlayWithoutASongNameIsNamedAsItIsRead()
        {
            var fourK = KeymodeKey.Vsrg(4);
            await playStore.UpsertAsync(MakePlay("nameless.ortr", "h-nameless", fourK, "", 97.0, 15.0, null, "S"));
            var plays = new ProfileSummaryService(playStore, clock: () => FixedNow).GetHistory(fourK);
            Assert.That(plays.Single().Title, Is.EqualTo(Texts.Profile.ChartNameless()));

            using var folder = new TextFolder();
            folder.Write("en", "profile", "profile-chart-nameless = Nameless\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            // The plays read before the words changed, searched by the words shown now.
            var listed = ProfileInsights.Build(plays, new ProfileFilter(ProfilePeriod.All), ProfileMeasure.Rating,
                DateOnly.FromDateTime(FixedNow.UtcDateTime), TimeZoneInfo.Utc, ProfileListing.Default with { Query = "nameless" }).Listed;
            Assert.That(listed.Select(p => p.Title), Is.EqualTo(new[] { "Nameless" }));
        }

        [Test]
        public async Task APlaysModsAndRulesAreNamedAsTheyAreRead()
        {
            var fourK = KeymodeKey.Vsrg(4);
            await playStore.UpsertAsync(MakePlay("fast.ortr", "h-fast", fourK, "Fast", 97.0, 15.0, null, "S", mods: "double-time")
                with { JudgeLevel = 7 });
            var plays = new ProfileSummaryService(playStore, clock: () => FixedNow).GetHistory(fourK);
            var play = plays.Single();
            var chosen = new ProfileFilter(ProfilePeriod.All, Mods: play.Mods);
            Assert.That((play.Mods.Value, play.Rules?.Value), Is.EqualTo((Texts.Mods.FasterSpeedBadge(), Texts.Common.JudgeLevel(7))));

            using var folder = new TextFolder();
            folder.Write("en", "mods", "mods-faster-speed-badge = Quick\n");
            folder.Write("en", "common", "common-judge-level = Judge { $level }\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            Assert.That((play.Mods.Value, play.Rules?.Value), Is.EqualTo(("Quick", "Judge 7")));
            Assert.That(chosen.Matches(play), Is.True, "a filter chosen before the words changed keeps the same plays");
        }

        private static PlayRecord MakePlay(
            string replayPath,
            string chartHash,
            KeymodeKey keymode,
            string chartName,
            double accuracy,
            double? rhythmScore,
            double? pp,
            string grade,
            double playbackRate = 1.0,
            string mods = "")
        {
            return new PlayRecord
            {
                ReplayPath = replayPath,
                ChartHash = chartHash,
                ChartName = chartName,
                Mode = keymode.Mode,
                KeyCount = keymode.KeyCount,
                ScratchMask = keymode.ScratchMask,
                Halves = keymode.StoredHalves,
                Score = 950_000,
                // As played, three points and the grade apart from the R7 values the profile shows.
                Accuracy = accuracy - 3.0,
                AccuracyE5 = (long)Math.Round((accuracy - 3.0) * 100_000.0),
                MaxCombo = 512,
                Grade = "D",
                PlaybackRate = playbackRate,
                RatePermille = (int)Math.Round(playbackRate * 1000.0),
                Mods = mods,
                PlayedAtUtc = FixedNow.AddHours(-2).ToString("O", CultureInfo.InvariantCulture),
                RhythmScore = rhythmScore,
                R7Version = R7Evaluator.Version,
                R7Grade = grade,
                R7Accuracy = accuracy,
                R7AccuracyE5 = (long)Math.Round(accuracy * 100_000.0),
                Pp = pp
            };
        }

        private sealed class StubSkillsetProvider : IProfileSkillsetProvider
        {
            private readonly IReadOnlyDictionary<string, IReadOnlyList<ProfileSkillsetValue>> map;

            public StubSkillsetProvider(IReadOnlyDictionary<string, IReadOnlyList<ProfileSkillsetValue>> map) =>
                this.map = map;

            public IReadOnlyList<ProfileSkillsetValue>? GetSkillsets(
                string chartHash,
                KeymodeKey keymode,
                double playbackRate,
                double accuracyPercent) =>
                map.TryGetValue(chartHash, out var list) ? list : null;
        }
    }
}
