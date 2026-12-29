using OpenRT.Beatmaps;

namespace OpenRT.Tests
{
    [TestFixture]
    public class NoteDensityTests
    {
        private static HitNote Note(int startMs, string type = "tap", int? endMs = null) => new()
        {
            StartTime = TimeSpan.FromMilliseconds(startMs),
            TypeString = type,
            EndTime = endMs is int end ? TimeSpan.FromMilliseconds(end) : null
        };

        private static BeatmapDifficulty Chart(params HitNote[] notes)
        {
            var difficulty = new BeatmapDifficulty { Notes = notes.ToList() };
            difficulty.Summarize();
            return difficulty;
        }

        private static BeatmapSet Set(params BeatmapDifficulty[] difficulties)
        {
            var set = new BeatmapSet();
            foreach (var difficulty in difficulties)
            {
                difficulty.ParentSet = set;
                set.Difficulties.Add(difficulty);
            }
            return set;
        }

        [Test]
        public void BarsAreNoteCountsScaledToTheFullestOne()
        {
            var notes = new[] { Note(0), Note(10), Note(20), Note(30), Note(2500), Note(3999, "hold", 4000) };

            var density = NoteDensity.Of(notes, 4);

            Assert.That(density, Is.EqualTo(new[] { 1f, 0f, 0.25f, 0.25f }));
        }

        [Test]
        public void TheBarsCoverTheMusicWhenItsLengthIsKnown()
        {
            var notes = new[] { Note(0), Note(3000), Note(20_000) };

            var density = NoteDensity.Of(notes, 4, songLengthMs: 8000);

            Assert.That(density, Is.EqualTo(new[] { 1f, 1f, 0f, 1f }), "a note past the end belongs to the last bar");
        }

        [Test]
        public void AChartWithoutNotesGivesAFlatLine()
        {
            Assert.That(NoteDensity.Of(Array.Empty<HitNote>(), 92), Is.EqualTo(new float[92]));
            Assert.That(NoteDensity.Of(new[] { Note(100, "mine") }, 3), Is.EqualTo(new float[3]), "mines are not counted");
            Assert.That(NoteDensity.Of(new[] { Note(0) }, 3), Is.EqualTo(new[] { 1f, 0f, 0f }), "a chart of no length");
            Assert.Throws<ArgumentOutOfRangeException>(() => NoteDensity.Of(Array.Empty<HitNote>(), 0));
        }

        [Test]
        public void TheChartWithTheMostNotesToHitIsUsed()
        {
            var mines = Chart(Note(0), Note(1, "mine"), Note(2, "mine"), Note(3, "mine"));
            var notes = Chart(Note(0), Note(1000));
            var one = Chart(Note(0));

            Assert.That(NoteDensity.Densest(Set(one, mines, notes)), Is.SameAs(notes));
            Assert.That(NoteDensity.Densest(Set()), Is.Null);
        }

        [Test]
        public void ACancelledCountStops()
        {
            var cancelled = new CancellationToken(canceled: true);

            Assert.Throws<OperationCanceledException>(() => NoteDensity.Of(new[] { Note(0) }, 4, cancellationToken: cancelled));
        }

        [Test]
        public async Task TheCacheAnswersAgainWithTheSameBarsAndForgetsTheOldest()
        {
            var cache = new NoteDensityCache(capacity: 2);
            var first = Set(Chart(Note(0), Note(900)));
            var second = Set(Chart(Note(0)));
            var third = Set(Chart(Note(0)));

            var bars = await cache.GetAsync(first, 4);
            Assert.That(bars, Is.EqualTo(new[] { 1f, 0f, 0f, 1f }));
            Assert.That(await cache.GetAsync(first, 4), Is.SameAs(bars));
            Assert.That(await cache.GetAsync(first, 5), Has.Length.EqualTo(5));
            Assert.That(await cache.GetAsync(first, 4, songLengthMs: 1800), Is.EqualTo(new[] { 1f, 0f, 1f, 0f }));

            // Two entries fit: the first length-less one is gone by now.
            var again = await cache.GetAsync(first, 4);
            Assert.That(again, Is.Not.SameAs(bars));
            await cache.GetAsync(second, 4);
            Assert.That(await cache.GetAsync(first, 4), Is.SameAs(again), "used last, so it stays");
            await cache.GetAsync(third, 4);
            Assert.That(await cache.GetAsync(first, 4), Is.SameAs(again));
        }

        [Test]
        public async Task AChartThatCannotBeReadIsFlatAndReadAgainLater()
        {
            var cache = new NoteDensityCache();
            var unreadable = Chart();
            unreadable.IsLoaded = false;
            var set = Set(unreadable);

            var bars = await cache.GetAsync(set, 3);
            Assert.That(bars, Is.EqualTo(new float[3]));
            Assert.That(await cache.GetAsync(set, 3), Is.Not.SameAs(bars));
            Assert.That(await cache.GetAsync(Set(), 3), Is.EqualTo(new float[3]));
        }

        [Test]
        public void ACancelledRequestReadsNothing()
        {
            var cache = new NoteDensityCache();
            var cancelled = new CancellationToken(canceled: true);

            var task = cache.GetAsync(Set(Chart(Note(0))), 4, cancellationToken: cancelled);

            Assert.That(task.IsCanceled, Is.True);
        }

        [Test]
        public async Task AnArchiveChartIsReadWithoutKeepingItsNotes()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-density-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string archive = Path.Combine(root, "song.rtm");
                using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
                {
                    using var writer = new StreamWriter(zip.CreateEntry("chart.rtm.json").Open());
                    writer.Write("""{"notes":[{"key":"a","time":0},{"key":"b","time":100},{"key":"c","time":1000}]}""");
                }
                var set = RtmParser.ReadArchive(archive)!;

                var bars = await new NoteDensityCache().GetAsync(set, 2);

                Assert.That(bars, Is.EqualTo(new[] { 1f, 0.5f }));
                Assert.That(set.Difficulties[0].IsLoaded, Is.False);
                Assert.That(set.Difficulties[0].Notes, Is.Empty);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public async Task ExtremeSongLengthsClampTheCacheKeyWithoutWrappingNegative()
        {
            var cache = new NoteDensityCache();
            var set = Set(Chart(Note(0), Note(1000)));

            var atLongMax = await cache.GetAsync(set, 4, songLengthMs: (double)long.MaxValue);
            var atDoubleMax = await cache.GetAsync(set, 4, songLengthMs: double.MaxValue);

            Assert.That(atLongMax, Is.EqualTo(new[] { 1f, 0f, 0f, 0f }));
            Assert.That(atDoubleMax, Is.SameAs(atLongMax), "both lengths clamp to the same long.MaxValue key");
        }
    }
}
