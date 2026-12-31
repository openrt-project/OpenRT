using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.Tests.Storage;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// Charts with the same notes share their identity and their scores, however their map writes the overall difficulty, the
    /// tempo and the offset of the song. Their ratings are their own, and a replay follows the notes to where they lie.
    /// </summary>
    [TestFixture]
    public class ChartsOfOneIdentityTests
    {
        private const long Moved = 24 * TimeSpan.TicksPerMillisecond;

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-one-identity-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        /// <summary>A map of four lanes with a chord, whose notes and beats start <paramref name="offsetMs"/> later.</summary>
        private BeatmapSet Map(
            int od = 8, int beatMs = 500, int offsetMs = 0, string scroll = "-100", string chord = "64 192", bool tapUnderTheHold = false)
        {
            string songs = Path.Combine(root, Guid.NewGuid().ToString("N")), folder = Path.Combine(songs, "set");
            Directory.CreateDirectory(folder);
            var lines = chord.Split(' ').Select(x => $"{x},192,{1000 + offsetMs},1,0,0:0:0:0:")
                .Append($"320,192,{2000 + offsetMs},1,0,0:0:0:0:")
                .Append($"448,192,{3000 + offsetMs},1,0,0:0:0:0:");
            if (tapUnderTheHold) lines = lines.Append($"64,192,{4000 + offsetMs},1,0,0:0:0:0:");
            File.WriteAllText(Path.Combine(folder, "chart.osu"),
                "osu file format v14\n\n[General]\nAudioFilename: virtual\nMode: 3\n\n[Metadata]\nTitle:Made Up\nVersion:4K\n\n"
                + $"[Difficulty]\nCircleSize:4\nOverallDifficulty:{od}\n\n[TimingPoints]\n{offsetMs},{beatMs},4,1,0,100,1,0\n"
                + $"{offsetMs + 1500},{scroll},4,1,0,100,0,0\n\n[HitObjects]\n" + string.Join("\n", lines) + "\n");
            BeatmapSet set = new ExternalFolderChartSource(songs).ScanSets().Single();
            string listed = set.Difficulties[0].RatingHash;
            Assert.That(RtmParser.LoadDifficulty(set.Difficulties[0]), Is.True);
            Assert.That(set.Difficulties[0].RatingHash, Is.EqualTo(listed), "the listed chart has the value of the loaded one");
            Assert.That(listed, Has.Length.EqualTo(RatingHash.HexLength));
            return set;
        }

        private IEnumerable<(string What, BeatmapSet Set)> Edits()
        {
            yield return ("the overall difficulty", Map(od: 5));
            yield return ("the tempo", Map(beatMs: 400));
            yield return ("the offset", Map(offsetMs: 24));
            yield return ("the order in a chord", Map(chord: "192 64"));
        }

        [Test]
        public void AnEditedMapKeepsItsIdentityAndGetsRatingsOfItsOwn()
        {
            BeatmapDifficulty made = Map().Difficulties[0];
            BeatmapDifficulty again = Map().Difficulties[0], slower = Map(scroll: "-200").Difficulties[0], other = Map(tapUnderTheHold: true).Difficulties[0];
            Assert.Multiple(() =>
            {
                Assert.That((again.ChartHash, again.RatingHash), Is.EqualTo((made.ChartHash, made.RatingHash)));
                Assert.That((slower.ChartHash, slower.RatingHash), Is.EqualTo((made.ChartHash, made.RatingHash)), "no rating reads the scroll speed");
                Assert.That(other.ChartHash, Is.Not.EqualTo(made.ChartHash));
                foreach (var (what, set) in Edits())
                {
                    Assert.That(set.Difficulties[0].ChartHash, Is.EqualTo(made.ChartHash), what);
                    Assert.That(RatingCache.KeyOf(set.Difficulties[0]), Is.Not.EqualTo(RatingCache.KeyOf(made)), what);
                }
            });
        }

        [Test]
        public void TheRatingsOfEachEditAreItsOwn()
        {
            using var cache = new RatingCache(Path.Combine(root, "ratings.json"), persist: false);
            BeatmapDifficulty made = Map().Difficulties[0];
            ChartRatings first = cache.RateNow(made);

            foreach (var (what, set) in Edits())
            {
                ChartRatings edited = cache.RateNow(set.Difficulties[0]);
                Assert.That(edited, Is.Not.SameAs(first), what);
                Assert.That(edited.At.Select(at => at.Rr), Is.EqualTo(RatingCache.Rate(set.Difficulties[0]).At.Select(at => at.Rr)), what);
            }
            Assert.That(cache.RateNow(Map().Difficulties[0]), Is.SameAs(first), "the same chart in another folder");
        }

        // RhythmTyper's rating reads the end that a file states, and a hold given by its length has none.
        [Test]
        public void AHoldGivenByItsLengthHasTheIdentityOfItsTwinAndRatingsOfItsOwn()
        {
            static (BeatmapSet Set, BeatmapDifficulty Chart) Holds(bool byLength)
            {
                var (set, chart) = R7RatingFixtures.TypingChart(3);
                // The star rating knows the keys as a map writes them, in small letters.
                foreach (HitNote note in chart.Notes) note.Key = note.Key.ToLowerInvariant();
                foreach (HitNote hold in chart.Notes.Where(note => byLength && note.Type == NoteType.Hold))
                    (hold.Duration, hold.EndTime) = (hold.EndTime - hold.StartTime, null);
                NotesIdentity.Give(chart);
                chart.RatingHash = RatingHash.Of(chart, set.Meta);
                return (set, chart);
            }

            var (_, byEnd) = Holds(byLength: false);
            var (_, byLength) = Holds(byLength: true);

            Assert.That(byLength.ChartHash, Is.EqualTo(byEnd.ChartHash));
            Assert.That(RatingCache.Rate(byLength).At[1].Sr, Is.Not.EqualTo(RatingCache.Rate(byEnd).At[1].Sr), "the two are rated differently");
            Assert.That(byLength.RatingHash, Is.Not.EqualTo(byEnd.RatingHash));
        }

        [Test]
        public void ChartsWithoutAnIdentityShareNoRatings()
        {
            static BeatmapDifficulty Named(string name)
            {
                var set = new BeatmapSet { SetKey = name, FolderPath = "charts/" + name };
                var chart = new BeatmapDifficulty { Name = name, EntryName = name, HasNoIdentity = true, ParentSet = set };
                set.Difficulties.Add(chart);
                return chart;
            }

            Assert.That(RatingHash.Of(Named("a"), new BeatmapMeta()), Is.Empty);
            Assert.That(RatingCache.KeyOf(Named("a")), Is.Not.EqualTo(RatingCache.KeyOf(Named("b"))));
        }

        [Test]
        public void ChartsOfOneNameAndOneIdentityAreReadFromTheirOwnFiles([Values] bool added)
        {
            string songs = Path.Combine(root, "twins"), folder = Path.Combine(songs, "set");
            Directory.CreateDirectory(folder);
            foreach (int od in new[] { 5, 8 })
                File.Copy(Path.Combine(Map(od).FolderPath, "chart.osu"), Path.Combine(folder, $"od{od}.osu"));
            BeatmapSet set = new ExternalFolderChartSource(songs).ScanSets().Single();
            Assert.That(set.Difficulties.Select(d => d.OverallDifficulty), Is.EqualTo(new[] { 5.0, 8.0 }));
            // Another file before them moves each to the place of the next.
            if (added) File.Copy(Path.Combine(Map(tapUnderTheHold: true).FolderPath, "chart.osu"), Path.Combine(folder, "a.osu"));

            Assert.That(set.Difficulties.Select(d => RtmParser.ReadDetached(d)!.OverallDifficulty), Is.EqualTo(new[] { 5.0, 8.0 }));
        }

        private static object ResultsOf(PlayRecord play) => (play.Score, play.AccuracyE5, play.MaxCombo,
            (play.Marvelous, play.Perfect, play.Great, play.Good, play.Bad, play.Miss),
            play.R7Score, play.R7AccuracyE5, play.R7Grade, play.FirstTicks);

        private static PlayRecord Evaluate(OrtrReplay replay, BeatmapSet set) =>
            PlayEvaluator.Evaluate(replay, "Replays/play.ortr", "", 100, 100, set, set.Difficulties[0]);

        [Test]
        public void AReplayIsJudgedAlikeOnAChartWhoseNotesMoved([Values(1, 2, 3)] int seed, [Values] bool lanes, [Values(Moved, -Moved * 90)] long by)
        {
            BeatmapSet Chart(long at)
            {
                var (set, chart) = lanes ? R7RatingFixtures.LaneChart(seed) : R7RatingFixtures.TypingChart(seed, typingSections: true);
                foreach (HitNote note in chart.Notes)
                {
                    note.StartTime += TimeSpan.FromTicks(at);
                    if (note.EndTime is TimeSpan end) note.EndTime = end + TimeSpan.FromTicks(at);
                }
                foreach (TypingSection section in chart.TypingSections)
                {
                    section.StartTime += TimeSpan.FromTicks(at);
                    section.EndTime += TimeSpan.FromTicks(at);
                }
                NotesIdentity.Give(chart);
                return set;
            }

            BeatmapSet then = Chart(0), now = Chart(by);
            Assert.That(now.Difficulties[0].ChartHash, Is.EqualTo(then.Difficulties[0].ChartHash));
            Assert.That(now.Difficulties[0].FirstTicks, Is.EqualTo(then.Difficulties[0].FirstTicks + by));
            OrtrReplay replay = R7RatingFixtures.Play(then.Difficulties[0], seed, 1500, paused: lanes);
            replay.FirstTicks = then.Difficulties[0].FirstTicks;
            byte[] saved = OrtrPackage.EncodeReplayCbor(replay);

            Assert.That(ResultsOf(Evaluate(replay, now)), Is.EqualTo(ResultsOf(Evaluate(replay, then))));
            Assert.That(OrtrPackage.Rejudge(replay, now.Difficulties[0]).Summary, Is.EqualTo(OrtrPackage.Rejudge(replay, then.Difficulties[0]).Summary));
            Assert.That(OrtrPackage.EncodeReplayCbor(replay), Is.EqualTo(saved), "the replay is still as it was recorded");
        }

        [Test]
        public void AReplayMovesOnlyOnItsOwnChartAndOnlyWhenItSaysWhereItWasPlayed()
        {
            OrtrReplay replay = R7RatingFixtures.Play(Map().Difficulties[0], 1);
            string chart = replay.ChartHashHex!;

            Assert.That(replay.MovedTo(chart, Moved), Is.SameAs(replay), "it does not say where the notes lay");
            replay.FirstTicks = 0;
            Assert.That(replay.MovedTo(new string('0', 64), Moved), Is.SameAs(replay), "another chart");
            Assert.That(replay.MovedTo(chart, 0), Is.SameAs(replay));
            OrtrReplay moved = replay.MovedTo(chart, Moved);
            Assert.That(moved.Events.Select(e => e.TimeTicks), Is.EqualTo(replay.Events.Select(e => e.TimeTicks + Moved)));
            Assert.That(moved.MovedTo(chart, Moved), Is.SameAs(moved), "it moves once");
            replay.Events[^1] = replay.Events[^1] with { TimeTicks = ChartTime.MaxMagnitudeTicks };
            Assert.That(() => replay.MovedTo(chart, 1), Throws.TypeOf<InvalidDataException>());
        }

        [Test]
        public void APlaySaysWhereTheNotesLayAndWhatTheChartWasRatedFrom()
        {
            BeatmapSet set = Map(offsetMs: 24);
            OrtrReplay replay = LaneReplays.Late(set, root, lateMs: 5);
            Assert.That(replay.FirstTicks, Is.EqualTo(TimeSpan.FromMilliseconds(1024).Ticks));

            var written = ReplayPath.WriteAtomic(root, replay, "Play");
            OrtrReplay read = OrtrPackage.Read(ReplayPath.ResolveFullPath(root, written.RelativePath)).Replay;
            Assert.That(read.FirstTicks, Is.EqualTo(replay.FirstTicks));

            using var database = OpenRtDatabase.Open(root);
            var plays = new PlayStore(database);
            PlayRecord made = Evaluate(replay, set), unsaid = made with { ReplayPath = "Replays/older.ortr", ReplaySha256 = new string('c', 64), FirstTicks = null, RatingHash = "" };
            plays.UpsertBatchAsync(new[] { made, unsaid }).GetAwaiter().GetResult();

            PlayRecord kept = plays.GetByReplayPath(made.ReplayPath)!;
            Assert.That((kept.FirstTicks, kept.RatingHash), Is.EqualTo((replay.FirstTicks, set.Difficulties[0].RatingHash)));
            PlayRecord older = plays.GetByReplayPath(unsaid.ReplayPath)!;
            Assert.That((older.FirstTicks, older.RatingHash), Is.EqualTo(((long?)null, "")));
        }

        [TestCase(5)]
        [TestCase(10)]
        public void AnOsuManiaPlayKeepsItsWindowsWhenTheMapGetsAnotherOverallDifficulty(int now)
        {
            BeatmapSet then = Map(od: 8), edited = Map(od: now);
            OrtrReplay replay = LaneReplays.Late(then, root, lateMs: 55);

            Assert.That(OrtrPackage.OdPlayed(replay, now), Is.EqualTo(8.0));
            Assert.That(ResultsOf(Evaluate(replay, edited)), Is.EqualTo(ResultsOf(Evaluate(replay, then))));
        }
    }
}
