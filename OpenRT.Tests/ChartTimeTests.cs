using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;

namespace OpenRT.Tests
{
    /// <summary>Chart times are <see cref="TimeSpan"/>s, rounded once to the nearest 100 ns tick when the chart is read.</summary>
    [TestFixture]
    public class ChartTimeTests
    {
        private const long TicksPerMillisecond = TimeSpan.TicksPerMillisecond;

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-time-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private BeatmapSet LoadSet(string metaJson, string difficultyJson)
        {
            string dir = Path.Combine(root, "set");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "meta.json"), metaJson);
            File.WriteAllText(Path.Combine(dir, "n.rtm.json"), difficultyJson);
            return RtmParser.LoadFromDirectory(dir)!;
        }

        private static string Meta(string extra = "", string timingPoints = "[]") =>
            "{ " + extra + " 'timingPoints': " + timingPoints + ", 'difficulties': [ { 'name': 'Normal', 'filename': 'n.rtm.json' } ] }";

        private static string Difficulty(string notes, string typingSections = "") =>
            "{ 'name': 'Normal', 'overallDifficulty': 5, 'notes': [" + notes + "], 'typingSections': [" + typingSections + "] }";

        private static TimeSpan Ticks(long ticks) => TimeSpan.FromTicks(ticks);

        [TestCase(1000.0, 10_000_000L)]
        [TestCase(1000.4, 10_004_000L)]
        [TestCase(1000.5, 10_005_000L)]
        [TestCase(0.4, 4_000L)]
        [TestCase(-1000.5, -10_005_000L)]
        [TestCase(1.00004, 10_000L)]
        [TestCase(1.00006, 10_001L)]
        [TestCase(0.03125, 313L)]     // 312.5 ticks exactly: a tie goes away from zero, not to the even 312
        [TestCase(-0.03125, -313L)]
        [TestCase(0.09375, 938L)]     // 937.5 ticks
        public void FractionalMillisecondsRoundToTheNearestTick(double milliseconds, long expectedTicks)
        {
            Assert.That(ChartTime.FromMilliseconds(milliseconds).Ticks, Is.EqualTo(expectedTicks));
        }

        [TestCase(1.2345, 12_345_000L)]
        [TestCase(1.2344, 12_344_000L)]
        [TestCase(0.0005, 5_000L)]
        [TestCase(18.78, 187_800_000L)]
        [TestCase(0.0, 0L)]
        [TestCase(-1.2345, -12_345_000L)]
        [TestCase(0.00000005, 1L)]    // half a tick, as seconds, rounds away from zero
        public void SecondsConvertToTicks(double seconds, long expectedTicks)
        {
            Assert.That(ChartTime.FromSeconds(seconds).Ticks, Is.EqualTo(expectedTicks));
        }

        [TestCase(2_147_483_646L)]
        [TestCase(-2_147_483_646L)]
        [TestCase(2_147_483_647L)]
        [TestCase(2_147_483_648L)]
        [TestCase(1_000_000_000_000L)]
        public void WholeMillisecondsWithinTheCapAreExact(long milliseconds)
        {
            Assert.That(ChartTime.FromMilliseconds(milliseconds).Ticks, Is.EqualTo(milliseconds * TicksPerMillisecond));
            Assert.That(ChartTime.FromMilliseconds((double)milliseconds).Ticks, Is.EqualTo(milliseconds * TicksPerMillisecond));
        }

        [TestCase(2e303)]
        [TestCase(5e33)]
        [TestCase(1e18)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(1e15)]
        public void ExtremeMillisecondsClampToTheCap(double milliseconds)
        {
            Assert.That(ChartTime.FromMilliseconds(milliseconds), Is.EqualTo(ChartTime.MaxMagnitude));
            Assert.That(ChartTime.FromMilliseconds(-milliseconds), Is.EqualTo(-ChartTime.MaxMagnitude));
        }

        [Test]
        public void ExtremeSecondsClampToTheCap()
        {
            Assert.That(ChartTime.FromSeconds(1e300), Is.EqualTo(ChartTime.MaxMagnitude));
            Assert.That(ChartTime.FromSeconds(double.NegativeInfinity), Is.EqualTo(-ChartTime.MaxMagnitude));
        }

        [Test]
        public void NaNIsNotATime()
        {
            Assert.That(() => ChartTime.FromMilliseconds(double.NaN), Throws.InstanceOf<OverflowException>());
            Assert.That(() => ChartTime.FromSeconds(double.NaN), Throws.InstanceOf<OverflowException>());
        }

        [Test]
        public void TheSumOfFourCappedTimesStillFits()
        {
            var cap = ChartTime.MaxMagnitude;

            Assert.That(() => cap + cap + cap + cap, Throws.Nothing);
            Assert.That(() => -cap - cap - cap - cap, Throws.Nothing);
            Assert.That(cap.Ticks, Is.EqualTo(TimeSpan.MaxValue.Ticks / 4));
        }

        [TestCase(1L, "0.0001")]
        [TestCase(12_345_678L, "1234.5678")]
        [TestCase(21_474_836_460_000L, "2147483646")]
        [TestCase(-9_999_999L, "-999.9999")]
        [TestCase(10_005_000L, "1000.5")]
        public void MillisecondsOfATimeAreTheDoubleItsDecimalTextParsesTo(long ticks, string milliseconds)
        {
            double parsed = double.Parse(milliseconds, CultureInfo.InvariantCulture);

            Assert.That(ChartTime.ToMilliseconds(Ticks(ticks)), Is.EqualTo(parsed));
            Assert.That(ChartTime.ToSeconds(Ticks(ticks)), Is.EqualTo(parsed / 1000.0));
        }

        [Test]
        public void MinAndMaxPickTheEarlierAndLaterTime()
        {
            Assert.That(ChartTime.Min(Ticks(5), Ticks(7)), Is.EqualTo(Ticks(5)));
            Assert.That(ChartTime.Max(Ticks(5), Ticks(7)), Is.EqualTo(Ticks(7)));
            Assert.That(ChartTime.Max(Ticks(-5), Ticks(-7)), Is.EqualTo(Ticks(-5)));
        }

        [TestCase(10_000_000L, 1)]
        [TestCase(14_999_999L, 1)]
        [TestCase(15_000_001L, 2)]
        [TestCase(5_000_000L, 0)]     // 0.5 s: a tie goes to the even second
        [TestCase(-15_000_001L, -2)]
        public void WholeSecondsRoundToTheNearest(long ticks, int expected)
        {
            Assert.That(ChartTime.ToWholeSeconds(Ticks(ticks)), Is.EqualTo(expected));
        }

        [Test]
        public void WholeSecondsAreLimitedToTheRangeOfAnInt()
        {
            Assert.That(ChartTime.ToWholeSeconds(ChartTime.MaxMagnitude), Is.EqualTo(int.MaxValue));
            Assert.That(ChartTime.ToWholeSeconds(-ChartTime.MaxMagnitude), Is.EqualTo(int.MinValue));
        }

        [Test]
        public void TapTimesAreReadWithoutLosingTheFraction()
        {
            var set = LoadSet(Meta(), Difficulty(@"
                { 'key': 'a', 'time': 1000.4, 'type': 'tap' },
                { 'key': 's', 'time': 2000.5, 'type': 'tap' },
                { 'key': 'd', 'time': 3000.1234, 'type': 'catch' }"));

            var notes = set.Difficulties.Single().Notes;

            Assert.That(notes.Select(n => n.StartTime.Ticks), Is.EqualTo(new[] { 10_004_000L, 20_005_000L, 30_001_234L }));
            Assert.That(notes.Select(n => n.EffectiveEndTime), Is.EqualTo(notes.Select(n => n.StartTime)), "a tap ends where it starts");
        }

        [Test]
        public void HoldTimesAndDurationsAreReadWithoutLosingTheFraction()
        {
            var set = LoadSet(Meta(), Difficulty(@"
                { 'key': 'a', 'startTime': 1000.5, 'endTime': 1600.4, 'type': 'hold' },
                { 'key': 's', 'startTime': 2000.4, 'duration': 299.5, 'type': 'hold' }"));

            var notes = set.Difficulties.Single().Notes;

            Assert.That((notes[0].StartTime.Ticks, notes[0].EndTime?.Ticks, notes[0].EffectiveEndTime.Ticks), Is.EqualTo((10_005_000L, (long?)16_004_000L, 16_004_000L)));
            Assert.That((notes[1].StartTime.Ticks, notes[1].Duration?.Ticks, notes[1].EffectiveEndTime.Ticks), Is.EqualTo((20_004_000L, (long?)2_995_000L, 22_999_000L)),
                "an end derived from a duration is the sum of the rounded start and rounded duration");
        }

        [Test]
        public void TypingSectionTimesAndTheChartLengthAreTicks()
        {
            var set = LoadSet(Meta(), Difficulty(
                "{ 'key': 'a', 'time': 1000.4, 'type': 'tap' }",
                "{ 'text': 'hello', 'startTime': 3500.5, 'endTime': 4200.5 }"));

            var diff = set.Difficulties.Single();

            Assert.That((diff.TypingSections[0].StartTime.Ticks, diff.TypingSections[0].EndTime.Ticks), Is.EqualTo((35_005_000L, 42_005_000L)));
            Assert.That(diff.Length.Ticks, Is.EqualTo(42_005_000L));
        }

        [Test]
        public void NotesAtOneTickKeepTheirFileOrder()
        {
            var set = LoadSet(Meta(), Difficulty(@"
                { 'key': 'a', 'time': 1000.00004, 'type': 'tap' },
                { 'key': 's', 'time': 999.5, 'type': 'tap' },
                { 'key': 'd', 'time': 1000, 'type': 'tap' },
                { 'key': 'f', 'time': 1000.00001, 'type': 'tap' }"));

            Assert.That(set.Difficulties.Single().Notes.Select(n => n.Key), Is.EqualTo(new[] { "s", "a", "d", "f" }));
        }

        [Test]
        public void TimingPointSecondsConvertToTicks()
        {
            var set = LoadSet(
                Meta(timingPoints: "[ { 'time': 1.2345, 'bpm': 120 }, { 'time': 0.5, 'bpm': 90 } ]"),
                Difficulty(""));

            Assert.That(set.TimingPoints.Select(p => p.Time.Ticks), Is.EqualTo(new[] { 5_000_000L, 12_345_000L }));
        }

        [Test]
        public void TimingPointOffsetsAreMillisecondsAndWinOverSeconds()
        {
            var set = LoadSet(
                Meta(timingPoints: "[ { 'time': 1.2345, 'offset': 1234.5, 'bpm': 120 }, { 'offset': 2000.4, 'bpm': 90 } ]"),
                Difficulty(""));

            var diff = set.Difficulties.Single();

            Assert.That(set.TimingPoints.Select(p => p.Time.Ticks), Is.EqualTo(new[] { 12_345_000L, 20_004_000L }));
            Assert.That(diff.TimingPoints.Select(p => p.Time.Ticks), Is.EqualTo(new[] { 12_345_000L, 20_004_000L }));
        }

        [Test]
        public void ChartOffsetAndPreviewTimeAreReadInMilliseconds()
        {
            var set = LoadSet(Meta("'bpm': 140, 'offset': 1234.5, 'previewTime': 45678.4,"), Difficulty(""));

            Assert.That(set.Meta.Offset.Ticks, Is.EqualTo(12_345_000L));
            Assert.That(set.Meta.PreviewTime.Ticks, Is.EqualTo(456_784_000L));
            Assert.That(set.TimingPoints.Single().Time, Is.EqualTo(set.Meta.Offset), "a set without timing points anchors its grid at the offset");
        }

        [Test]
        public void ANumericStringIsReadAsATime()
        {
            var note = JsonConvert.DeserializeObject<HitNote>("{ 'key': 'a', 'time': '1000.5' }")!;

            Assert.That(note.StartTime.Ticks, Is.EqualTo(10_005_000L));
        }

        [Test]
        public void ANullOptionalTimeStaysAbsent()
        {
            var note = JsonConvert.DeserializeObject<HitNote>("{ 'key': 'a', 'time': 500, 'endTime': null }")!;

            Assert.That(note.EndTime, Is.Null);
            Assert.That(note.EffectiveEndTime, Is.EqualTo(ChartTime.FromMilliseconds(500)));
        }

        [TestCase("{ 'key': 'a', 'time': 'soon' }")]
        [TestCase("{ 'key': 'a', 'time': true }")]
        [TestCase("{ 'key': 'a', 'time': NaN }")]
        [TestCase("{ 'key': 'a', 'time': 'NaN' }")]
        [TestCase("{ 'key': 'a', 'time': [] }")]
        public void AnUnusableTimeIsRejectedAsInvalidJson(string json)
        {
            Assert.That(() => JsonConvert.DeserializeObject<HitNote>(json), Throws.InstanceOf<JsonSerializationException>());
        }

        [Test]
        public void ANullTypingSectionTimeIsRejected()
        {
            Assert.That(() => JsonConvert.DeserializeObject<TypingSection>("{ 'text': 'x', 'startTime': null, 'endTime': 10 }"),
                Throws.InstanceOf<JsonSerializationException>());
        }

        [TestCase("2147483646", 2_147_483_646L)]
        [TestCase("-2147483646", -2_147_483_646L)]
        [TestCase("2147483646.0", 2_147_483_646L)]
        [TestCase("'2147483646'", 2_147_483_646L)]
        public void TimesAroundTheEdgeOfAnIntStayExact(string json, long milliseconds)
        {
            var note = JsonConvert.DeserializeObject<HitNote>("{ 'key': 'a', 'time': " + json + " }")!;

            Assert.That(note.StartTime.Ticks, Is.EqualTo(milliseconds * TicksPerMillisecond));
        }

        [TestCase("2e303")]
        [TestCase("1e12345")]
        [TestCase("5e33")]
        [TestCase("99999999999999999999999")]
        [TestCase("'1e303'")]
        [TestCase("Infinity")]
        public void AnOversizedTimeClampsToTheCap(string json)
        {
            var note = JsonConvert.DeserializeObject<HitNote>("{ 'key': 'a', 'time': " + json + " }")!;
            var negative = JsonConvert.DeserializeObject<HitNote>("{ 'key': 'a', 'time': -" + json.Trim('\'') + " }");

            Assert.That(note.StartTime, Is.EqualTo(ChartTime.MaxMagnitude));
            Assert.That(negative!.StartTime, Is.EqualTo(-ChartTime.MaxMagnitude));
        }

        [Test]
        public void AChartWithExtremeTimesLoadsLikeTheGameLoadsIt()
        {
            var set = LoadSet(
                Meta("'offset': 1e303, 'previewTime': -1e303,", "[ { 'time': 2e300, 'bpm': 120 }, { 'offset': -5e33, 'bpm': 90 } ]"),
                Difficulty(@"
                    { 'key': 'a', 'time': -1e303, 'type': 'tap' },
                    { 'key': 's', 'time': 2147483646, 'type': 'tap' },
                    { 'key': 'd', 'time': -2147483646, 'type': 'tap' },
                    { 'key': 'f', 'startTime': 0, 'endTime': 5e33, 'type': 'hold' },
                    { 'key': 'g', 'startTime': 1e303, 'duration': 1e303, 'type': 'hold' }",
                    "{ 'text': 'x', 'startTime': 0, 'endTime': 2e303 }"));

            var cap = ChartTime.MaxMagnitude;
            var diff = set.Difficulties.Single();

            Assert.That(diff.Notes.Select(n => n.Key), Is.EqualTo(new[] { "a", "d", "f", "s", "g" }));
            Assert.That(diff.Notes[0].StartTime, Is.EqualTo(-cap));
            Assert.That(diff.Notes[1].StartTime, Is.EqualTo(ChartTime.FromMilliseconds(-2_147_483_646L)));
            Assert.That(diff.Notes[4].EffectiveEndTime, Is.EqualTo(cap + cap), "a start plus a duration cannot overflow");
            Assert.That(diff.Length, Is.EqualTo(cap + cap));
            Assert.That(set.Meta.Offset, Is.EqualTo(cap));
            Assert.That(set.Meta.PreviewTime, Is.EqualTo(-cap));
            Assert.That(set.TimingPoints.Select(p => p.Time), Is.EqualTo(new[] { -cap, cap }));

            Assert.That(() => GameplayTimeline.Breaks(diff.Notes, diff.TypingSections, 0.001), Throws.Nothing);
            Assert.That(() => GameplayTimeline.SkipTarget(diff.Notes, diff.TypingSections), Throws.Nothing);
            Assert.That(GameplayTimeline.EndOf(diff.Notes, diff.TypingSections), Is.EqualTo(cap + cap));
            Assert.That(() => new NoteColouring(diff.Notes, NoteColouring.PointsOf(diff), Defaults()), Throws.Nothing);

            // Rating steps through the notes' span in 400 ms sections, so a clamped span is refused instead of computed.
            var rating = OpenRT.Rating.RhythmRating.Rate(set, diff, 1.0);
            Assert.That(rating.Status, Is.EqualTo(OpenRT.Rating.RatingStatus.Failed));
            Assert.That(rating.ErrorCode, Is.EqualTo(OpenRT.Rating.RatingException.ChartTooLong));
        }

        private static NoteColouringOptions Defaults() =>
            new(true, RelativeSnapMode.Nearest, true, SnapPalette.Default, true, false, OpenRT.Framework.Graphics.Colour4.White);

        [Test]
        public void ATimingPointFarBeyondTheOldCapLoadsExactly()
        {
            var set = LoadSet(Meta(timingPoints: "[ { 'time': 3000000, 'bpm': 120 } ]"), Difficulty(""));

            Assert.That(set.TimingPoints.Single().Time, Is.EqualTo(TimeSpan.FromSeconds(3_000_000)));
        }

        [TestCase("NaN")]
        [TestCase("'NaN'")]
        public void AnUnusableTimingPointRejectsItsSetWithoutStoppingTheLibrary(string seconds)
        {
            string dir = Path.Combine(root, "bad-set");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "meta.json"), Meta(timingPoints: "[ { 'time': " + seconds + ", 'bpm': 120 } ]"));
            File.WriteAllText(Path.Combine(dir, "n.rtm.json"), Difficulty(""));

            BeatmapSet? set = null;
            Assert.That(() => set = RtmParser.LoadFromDirectory(dir), Throws.Nothing);
            Assert.That(set, Is.Null);
        }

        [Test]
        public void ANaNTimingPointSecondsIsRejectedBySettingIt()
        {
            var point = new TimingPoint();

            Assert.That(() => point.TimeSeconds = double.NaN, Throws.InstanceOf<OverflowException>());
            Assert.That(point.TimeSeconds, Is.Null, "the rejected value is not stored");
        }

        [Test]
        public void ANaNTimingPointOffsetRejectsItsSetWithoutStoppingTheLibrary()
        {
            string dir = Path.Combine(root, "bad-offset-set");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "meta.json"), Meta(timingPoints: "[ { 'offset': NaN, 'bpm': 120 } ]"));
            File.WriteAllText(Path.Combine(dir, "n.rtm.json"), Difficulty(""));

            BeatmapSet? set = null;
            Assert.That(() => set = RtmParser.LoadFromDirectory(dir), Throws.Nothing);
            Assert.That(set, Is.Null);
        }

        [Test]
        public void AnUnusableTimeSkipsOnlyItsDifficulty()
        {
            var set = LoadSet(Meta(), Difficulty("{ 'key': 'a', 'time': 'soon' }"));

            Assert.That(set.Difficulties, Is.Empty, "the unreadable difficulty is skipped, as any invalid difficulty is");
        }

        [TestCase(10_000_000L, "1000")]
        [TestCase(12_345_678L, "1234.5678")]
        [TestCase(10_005_000L, "1000.5")]
        [TestCase(-5L, "-0.0005")]
        [TestCase(0L, "0")]
        public void ATimeIsWrittenAsExactMilliseconds(long ticks, string expectedJson)
        {
            var note = new HitNote { Key = "a", Time = Ticks(ticks) };

            var json = JsonConvert.SerializeObject(note);

            Assert.That(json, Does.Contain("\"time\":" + expectedJson + ","));
            Assert.That(JsonConvert.DeserializeObject<HitNote>(json)!.Time, Is.EqualTo(Ticks(ticks)));
        }

        [Test]
        public void TheCapSurvivesAWriteAndRead()
        {
            var note = new HitNote { Key = "a", Time = ChartTime.MaxMagnitude, EndTime = -ChartTime.MaxMagnitude };

            var back = JsonConvert.DeserializeObject<HitNote>(JsonConvert.SerializeObject(note))!;

            Assert.That(back.Time, Is.EqualTo(ChartTime.MaxMagnitude));
            Assert.That(back.EndTime, Is.EqualTo(-ChartTime.MaxMagnitude));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void AChartIndexFromBeforeTickTimesIsRebuilt(int oldVersion)
        {
            string path = Path.Combine(root, "index.json");
            File.WriteAllText(path, "{ 'version': " + oldVersion + ", 'entries': { 'x.rtm': { 'length': 1, 'writeTicks': 1, 'setKey': 'x', "
                + "'meta': { 'offset': 1234, 'previewTime': 100 }, 'difficulties': [ { 'lengthMs': 4200 } ] } } }");

            var index = ChartIndex.Load(path);

            Assert.That(index.Version, Is.EqualTo(ChartIndex.CurrentVersion));
            Assert.That(index.Entries, Is.Empty);
            Assert.That(index.Changed, Is.True);
        }

        [Test]
        public void AChartIndexKeepsEveryTickAcrossSaveAndLoad()
        {
            string path = Path.Combine(root, "index.json");
            var index = new ChartIndex();
            var meta = new BeatmapMeta { Offset = Ticks(12_345_678), PreviewTime = Ticks(456_784_001) };
            meta.TimingPoints.Add(new TimingPoint { Offset = Ticks(-7), Bpm = 150 });
            meta.TimingPoints.Add(new TimingPoint { TimeSeconds = 1.2345, Bpm = 90 });
            index.Entries["x.rtm"] = new ChartIndexEntry
            {
                SetKey = "x",
                Meta = meta,
                Difficulties = { new DifficultySummary { Length = Ticks(42_005_001) }, new DifficultySummary { Length = ChartTime.MaxMagnitude + ChartTime.MaxMagnitude } }
            };

            index.Save(path);
            var loaded = ChartIndex.Load(path).Entries["x.rtm"];

            Assert.That(loaded.Meta.Offset, Is.EqualTo(Ticks(12_345_678)));
            Assert.That(loaded.Meta.PreviewTime, Is.EqualTo(Ticks(456_784_001)));
            Assert.That(loaded.Meta.TimingPoints.Select(p => p.Time), Is.EqualTo(new[] { Ticks(-7), Ticks(12_345_000) }));
            Assert.That(loaded.Difficulties.Select(d => d.Length), Is.EqualTo(new[] { Ticks(42_005_001), ChartTime.MaxMagnitude + ChartTime.MaxMagnitude }));
        }
    }
}
