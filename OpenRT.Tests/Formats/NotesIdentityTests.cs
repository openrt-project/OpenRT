using System.IO.Compression;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using static OpenRT.Tests.Formats.NotesIdentityExamples;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class NotesIdentityTests
    {
        private const long Latest = ChartTime.MaxMagnitudeTicks;

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-notes-identity-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private static NotesIdentity Of(JudgedChart chart)
        {
            Assert.That(NotesIdentity.TryCompute(chart, out NotesIdentity? identity, out string? fault), Is.True, fault);
            return identity!;
        }

        [Test]
        public void TheIdentityIsTheHashOfALineForEveryJudgedNoteAndSection()
        {
            JudgedChart chart = Keyboard(
                new[]
                {
                    Hold(15_000_000, 12, 23_000_000, OrtmHoldFlags.CatchEnd), Tap(10_000_000, 16), Tap(10_000_000, 13), Tap(5_000_000, 16),
                    Note(OrtmNoteKind.Catch, 25_000_000, 10)
                },
                Section(30_000_000, 50_000_000, "hello world"));

            bool written = NotesIdentity.TryWriteText(chart, out string? text, out long first, out string? fault);

            Assert.That(written, Is.True, fault);
            Assert.That(text, Is.EqualTo(
                "openrt notes " + NotesIdentity.Version + "\n" +
                "keyboard\n" +
                "0 16 tap\n" +
                "5000000 13 tap\n" +
                "5000000 16 tap\n" +
                "10000000 12 hold catchEnd=true end=18000000\n" +
                "20000000 10 catch\n" +
                "25000000 typing end=45000000 text=11:hello world\n"));
            Assert.That(first, Is.EqualTo(5_000_000));
            Assert.That(Of(chart), Is.EqualTo(new NotesIdentity(Sha256(text!), 5_000_000)));
            Assert.That(NotesIdentity.HashOf(text!), Is.EqualTo(Of(chart).Hash));
        }

        private static string Sha256(string text) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        // The hash is fed in pieces, and every short chart is one piece. The second chart differs only in its last line.
        [Test]
        public void ALongTextIsHashedToItsEnd()
        {
            JudgedChart Long(int lastLane)
            {
                var notes = Enumerable.Range(0, 5_000).Select(i => Tap(i * 1_000_003L, i % 41)).Append(Tap(6_000_000_000, lastLane));
                return Keyboard(notes.ToArray(), Section(7, 1_000_000, string.Concat(Enumerable.Range(0, 5_000).Select(i => i + " "))));
            }

            string TextOf(JudgedChart chart)
            {
                Assert.That(NotesIdentity.TryWriteText(chart, out string? text, out _, out string? fault), Is.True, fault);
                return text!;
            }

            JudgedChart[] charts = { Long(1), Long(2) };
            string[] texts = charts.Select(TextOf).ToArray();

            Assert.That(texts[0], Has.Length.GreaterThan(100_000));
            Assert.That(texts[1][..^10], Is.EqualTo(texts[0][..^10]));
            Assert.That(charts.Select(chart => Of(chart).Hash), Is.EqualTo(texts.Select(Sha256)).And.Unique);
        }

        [Test]
        public void ASummaryWithoutItsNotesIsNotTakenForAnEmptyChart()
        {
            var summary = new BeatmapDifficulty { IsLoaded = false, NoteCount = 500 };

            Assert.That(() => JudgedChart.From(summary), Throws.ArgumentException.With.Message.StartsWith("ERR_NOTES_IDENTITY_NOT_LOADED"));
        }

        [TestCase(5, OrtmHoldFlags.None, "ERR_NOTES_IDENTITY_KIND_UNKNOWN", TestName = "a kind of note this version does not know")]
        [TestCase(1, (OrtmHoldFlags)4, "ERR_NOTES_IDENTITY_KIND_UNKNOWN", TestName = "a hold with a property this version does not know")]
        public void AChartWithSomethingUnknownHasNoIdentity(int kind, OrtmHoldFlags flags, string code)
        {
            var play = new OrtmPlay { Notes = { new OrtmNote(0, 0), new OrtmNote(10, 3, (OrtmNoteKind)kind, 5, flags) } };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(play), out NotesIdentity? identity, out string? fault), Is.False);
            Assert.That(identity, Is.Null);
            Assert.That(fault, Does.StartWith(code).And.EndsWith("(note 1)"));
        }

        [Test]
        public void AKeyTheKeyboardDoesNotHaveIsNamedByItsPlace()
        {
            var chart = new BeatmapDifficulty { Notes = { new HitNote { Key = "a" }, new HitNote { Key = "\u00e9" } } };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(chart), out _, out string? fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_KEY_INVALID").And.EndsWith("(note 1)"));
        }

        // A length near the end of the 64-bit range would make an end that wraps round to the other side.
        [TestCase(Latest, long.MaxValue)]
        [TestCase(0, long.MinValue)]
        [TestCase(-Latest, long.MaxValue)]
        [TestCase(long.MaxValue, 1)]
        [TestCase(long.MinValue, -1)]
        public void ABrokenLengthTakesTheIdentityAway(long start, long length)
        {
            var hold = new OrtmPlay { Notes = { new OrtmNote(start, 0, OrtmNoteKind.Hold, length) } };
            var section = new OrtmPlay { TypingSections = { new OrtmTypingSection(0, 50, "one"), new OrtmTypingSection(start, length, "two") } };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(hold), out _, out string? fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE").And.EndsWith("(note 0)"));
            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(section), out _, out fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE").And.EndsWith("(typing section 1)"));
        }

        [TestCase(Latest + 1)]
        [TestCase(-Latest - 1)]
        public void AStatedEndIsNeverMovedIntoTheRange(long end)
        {
            var chart = new BeatmapDifficulty
            {
                Notes = { new HitNote { Key = "a", TypeString = "hold", RawStartTime = TimeSpan.Zero, EndTime = TimeSpan.FromTicks(end) } }
            };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(chart), out _, out string? fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE"));
        }

        [Test]
        public void AnEndThatIsWorkedOutStopsAtTheLastTime()
        {
            var chart = new BeatmapDifficulty
            {
                Notes = { new HitNote { Key = "a", TypeString = "hold", RawStartTime = TimeSpan.FromSeconds(1), Duration = TimeSpan.MaxValue } }
            };

            Assert.That(Of(JudgedChart.From(chart)), Is.EqualTo(Of(Keyboard(Hold(10_000_000, 10, Latest)))));
        }

        [Test]
        public void ALengthOnATapIsNotLookedAt()
        {
            var played = new BeatmapDifficulty { Notes = { new HitNote { Key = "a", RawStartTime = ChartTime.MaxMagnitude, Duration = TimeSpan.MaxValue } } };
            var package = new OrtmPlay { Notes = { new OrtmNote(Latest, 10, OrtmNoteKind.Tap, long.MaxValue, (OrtmHoldFlags)4) } };

            Assert.That(Of(JudgedChart.From(played)), Is.EqualTo(Of(Keyboard(Tap(Latest, 10)))));
            Assert.That(Of(JudgedChart.From(package)), Is.EqualTo(Of(Keyboard(Tap(Latest, 10)))));
        }

        [Test]
        public void WhichLanesAreScratchLanesDoesNotMatter()
        {
            OrtmPlay Play(ulong scratchMask) => new() { Mode = GameMode.Vsrg, KeyCount = 8, ScratchMask = scratchMask, Notes = { new OrtmNote(0, 0), new OrtmNote(5, 7) } };
            BeatmapDifficulty Played(ulong scratchMask) => OrtmPackage.BuildBeatmapDifficulty(
                new OrtmChart { Play = Play(scratchMask) }, 0, null, new List<TimingPoint>(), null, new HashSet<string>(), loadNotes: true);
            NotesIdentity eightKeys = Of(Lanes(8, Tap(0, 0), Tap(5, 7)));

            Assert.That(Played(1).Keymode.HasScratch, Is.True);
            Assert.That(new[] { Play(0), Play(1), Play(128) }.Select(play => Of(JudgedChart.From(play))), Is.All.EqualTo(eightKeys));
            Assert.That(new[] { Played(0), Played(1), Played(128) }.Select(played => Of(JudgedChart.From(played))), Is.All.EqualTo(eightKeys));
        }

        [Test]
        public void EveryTypeOfNoteHasItsOwnKind()
        {
            NoteType[] types = Enum.GetValues<NoteType>();

            Assert.That(types.Select(JudgedChart.KindOf), Is.EqualTo(types.Select(type => Enum.Parse<OrtmNoteKind>(type.ToString()))));
            // A type that is added later has no kind until someone gives it one, and a chart with it no identity.
            Assert.That(NotesIdentity.TryCompute(Lanes(4, Note(JudgedChart.KindOf((NoteType)99), 0, 0)), out _, out string? fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_KIND_UNKNOWN"));
        }

        [Test]
        public void WhatIsNotJudgedCannotTakeAnIdentityAway()
        {
            var chart = new BeatmapDifficulty
            {
                OverallDifficulty = double.NaN,
                TimingPoints = { new TimingPoint { Bpm = double.PositiveInfinity } },
                ScrollVelocities = { new ScrollVelocityPoint(0, double.NaN) },
                Notes = { new HitNote { Key = "a", Time = TimeSpan.FromSeconds(1) } },
                TypingSections = { new TypingSection { Text = "ends early", StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(2) } }
            };

            Assert.That(Of(JudgedChart.From(chart)), Is.EqualTo(Of(Keyboard(Tap(10_000_000, 10)))));
        }

        [Test]
        public void AMapReadInPlaceHasTheIdentityOfItsConvertedCopy()
        {
            string rtm = Path.Combine(root, "map.rtm");
            using (ZipArchive archive = ZipFile.Open(rtm, ZipArchiveMode.Create))
            {
                Add(archive, "meta.json",
                    """{"songName":"Song","artistName":"Artist","mapper":"Mapper","audioFile":"audio.ogg","bpm":120,"offset":0,"difficulties":[{"name":"Normal","filename":"normal.rtm.json"}]}""");
                Add(archive, "normal.rtm.json",
                    """
                    {
                      "name": "Normal",
                      "overallDifficulty": 5,
                      "notes": [
                        { "key": "j", "startTime": 1500.25, "duration": 800, "type": "hold", "catchStart": true },
                        { "key": ";", "time": 1000, "type": "mine" },
                        { "key": "a", "time": 1000, "type": "typing", "catchEnd": true, "endTime": 7000 },
                        { "key": " ", "time": 1000, "type": "catch" },
                        { "key": "q", "time": 2000, "endTime": 2500, "type": "HOLD", "catchEnd": true },
                        { "key": "7", "startTime": 3000, "duration": 1e300, "type": "hold" },
                        { "key": "x", "time": 4000 }
                      ],
                      "typingSections": [ { "text": "to\ntype \u00e9", "startTime": 500, "endTime": 900 } ]
                    }
                    """);
                Add(archive, "audio.ogg", "audio");
            }

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, "map.ortm"));
            BeatmapDifficulty? played = RtmParser.ReadDetached(RtmParser.ReadArchive(rtm)!.Difficulties.Single());

            Assert.That(converted.Succeeded, Is.True);
            JudgedChart inPlace = JudgedChart.From(played!);
            Assert.That(inPlace.Notes, Has.Count.EqualTo(7));
            Assert.That(inPlace.Notes.Select(note => note.Kind), Has.None.EqualTo(OrtmNoteKind.Mine));
            NotesIdentity.TryWriteText(inPlace, out string? inPlaceText, out _, out _);
            NotesIdentity.TryWriteText(JudgedChart.From(converted.Map!.Charts.Single().Play), out string? convertedText, out _, out _);
            Assert.That(inPlaceText, Is.Not.Null.And.EqualTo(convertedText));
        }

        private static void Add(ZipArchive archive, string name, string content)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}
