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

        // A length near the end of the 64-bit range makes an end that wraps round to the other side.
        [TestCase(Latest, long.MaxValue)]
        [TestCase(0, long.MinValue)]
        [TestCase(-Latest, long.MaxValue)]
        public void AHoldOfABrokenLengthHasNoIdentity(long start, long length)
        {
            var play = new OrtmPlay { Notes = { new OrtmNote(start, 0, OrtmNoteKind.Hold, length) } };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(play), out _, out string? fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE"));
        }

        [Test]
        public void ASectionBeyondTheLastTimeHasNoIdentity()
        {
            JudgedChart chart = Keyboard(Array.Empty<JudgedNote>(), Section(0, Latest + 1, "text"));

            Assert.That(NotesIdentity.TryCompute(chart, out _, out string? fault), Is.False);
            Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_TIME_OUT_OF_RANGE").And.EndsWith("(typing section 0)"));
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
