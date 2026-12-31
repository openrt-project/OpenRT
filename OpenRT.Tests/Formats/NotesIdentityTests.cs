using System.IO.Compression;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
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

        [TestCase(6, OrtmHoldFlags.None, "ERR_NOTES_IDENTITY_KIND_UNKNOWN", TestName = "a kind of note this version does not know")]
        [TestCase(1, (OrtmHoldFlags)4, "ERR_NOTES_IDENTITY_KIND_UNKNOWN", TestName = "a hold with a property this version does not know")]
        public void AChartWithSomethingUnknownHasNoIdentity(int kind, OrtmHoldFlags flags, string code)
        {
            var play = new OrtmPlay { Notes = { new OrtmNote(0, 0), new OrtmNote(10, 3, (OrtmNoteKind)kind, 5, flags) } };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(play), out NotesIdentity? identity, out string? fault), Is.False);
            Assert.That(identity, Is.Null);
            Assert.That(fault, Does.StartWith(code).And.EndsWith("(note 1)"));
        }

        // A later version of the map format may add a list to the play data. This version keeps it without knowing whether
        // it is judged, and so does a copy of the chart with mods.
        [Test]
        public void AMapWithPlayDataOfALaterVersionHasNoIdentity()
        {
            string Package(string name, Dictionary<int, byte[]> unknown)
            {
                var chart = new OrtmChart { Mode = GameMode.Vsrg, KeyCount = 4, Notes = { new OrtmNote(0, 0), new OrtmNote(10, 1) }, UnknownPlayKeys = unknown };
                var map = new OrtmMap { Title = "Song", Artist = "Artist", Mapper = "Mapper", Audio = "audio.ogg", TimingPoints = { new OrtmTimingPoint() }, Charts = { chart } };
                string path = Path.Combine(root, name);
                using PackageArchive assets = PackageArchive.Create();
                assets.SetText("audio.ogg", "audio");
                OrtmPackage.Write(path, map, assets);
                return path;
            }

            JudgedChart[] Readings(string package)
            {
                BeatmapDifficulty loaded = RtmParser.ReadArchive(package)!.Difficulties.Single();
                BeatmapDifficulty detached = RtmParser.ReadDetached(loaded)!;
                Assert.That(RtmParser.LoadDifficulty(loaded), Is.True);
                return new[]
                {
                    JudgedChart.From(OrtmPackage.Read(package).Map.Charts.Single().Play),
                    JudgedChart.From(detached),
                    JudgedChart.From(loaded),
                    JudgedChart.From(VsrgChartTransforms.Apply(loaded, new VsrgTransformOptions { Mirror = true }))
                };
            }

            // Key 15 with one number for each note.
            JudgedChart[] later = Readings(Package("later.ortm", new Dictionary<int, byte[]> { [15] = new byte[] { 0x82, 0x00, 0x01 } }));

            Assert.That(Readings(Package("plain.ortm", new Dictionary<int, byte[]>())).Take(3).Select(Of), Is.All.EqualTo(Of(Lanes(4, Tap(0, 0), Tap(10, 1)))));
            foreach (JudgedChart chart in later)
            {
                Assert.That(NotesIdentity.TryCompute(chart, out _, out string? fault), Is.False);
                Assert.That(fault, Does.StartWith("ERR_NOTES_IDENTITY_PLAY_DATA_UNKNOWN"));
            }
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

        [TestCase(-1L)]
        [TestCase(-10_000_000L)]
        [TestCase(long.MinValue)]
        public void ANegativeLengthAtTheFirstTimeDoesNotBecomeAHoldOfNoLength(long length)
        {
            var chart = new BeatmapDifficulty
            {
                Notes = { new HitNote { Key = "a", TypeString = "hold", RawStartTime = -ChartTime.MaxMagnitude, Duration = TimeSpan.FromTicks(length) } }
            };

            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(chart), out _, out _), Is.False);
        }

        [Test]
        public void ALengthOnATapIsNotLookedAt()
        {
            var played = new BeatmapDifficulty { Notes = { new HitNote { Key = "a", RawStartTime = ChartTime.MaxMagnitude, Duration = TimeSpan.MaxValue } } };
            var package = new OrtmPlay { Notes = { new OrtmNote(Latest, 10, OrtmNoteKind.Tap, long.MaxValue, (OrtmHoldFlags)4) } };

            Assert.That(Of(JudgedChart.From(played)), Is.EqualTo(Of(Keyboard(Tap(Latest, 10)))));
            Assert.That(Of(JudgedChart.From(package)), Is.EqualTo(Of(Keyboard(Tap(Latest, 10)))));
        }

        // A roll and a hold of the same time and length ask for different things, so they must never share an identity.
        [Test]
        public void ARollIsALineThatNoHoldCanHave()
        {
            JudgedChart rolls = Lanes(4, Tap(0, 0), Roll(10, 2, 30), Roll(10, 2, 29), Roll(10, 2, 10));

            Assert.That(NotesIdentity.TryWriteText(rolls, out string? text, out _, out string? fault), Is.True, fault);
            Assert.That(text, Is.EqualTo(
                "openrt notes " + NotesIdentity.Version + "\nlanes 4\n0 0 tap\n10 2 roll end=10\n10 2 roll end=29\n10 2 roll end=30\n"));
            foreach (OrtmHoldFlags flags in new[] { OrtmHoldFlags.None, OrtmHoldFlags.CatchStart, OrtmHoldFlags.CatchEnd })
                Assert.That(Of(Lanes(4, Hold(10, 2, 30, flags))), Is.Not.EqualTo(Of(Lanes(4, Roll(10, 2, 30)))), flags.ToString());
        }

        // No file can hold such flags, and no judge reads them, so they must not order the lines either.
        [Test]
        public void HoldPropertiesOfARollAreNotLookedAt()
        {
            JudgedChart With(OrtmHoldFlags first, OrtmHoldFlags second) =>
                Lanes(4, Roll(0, 1, 9) with { HoldFlags = first }, Roll(0, 1, 8) with { HoldFlags = second });

            NotesIdentity plain = Of(With(OrtmHoldFlags.None, OrtmHoldFlags.None));
            Assert.That(Of(With(OrtmHoldFlags.CatchEnd, OrtmHoldFlags.None)), Is.EqualTo(plain));
            Assert.That(Of(With(OrtmHoldFlags.CatchStart, OrtmHoldFlags.CatchEnd)), Is.EqualTo(plain));
            Assert.That(Of(With(OrtmHoldFlags.None, (OrtmHoldFlags)4)), Is.EqualTo(plain));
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
            string[] texts = EveryReadingOf(
                """
                "notes": [
                  { "key": "j", "startTime": 1500.25, "duration": 800, "type": "hold", "catchStart": true },
                  { "key": ";", "time": 1000, "type": "mine" },
                  { "key": "a", "time": 1000, "type": "typing", "catchEnd": true, "endTime": 7000 },
                  { "key": " ", "time": 1000, "type": "catch" },
                  { "key": "q", "time": 2000, "endTime": 2500, "type": "HOLD", "catchEnd": true },
                  { "key": "7", "startTime": 3000, "duration": 1e300, "type": "hold" },
                  { "key": "x", "time": 4000 },
                  { "key": "c", "time": 1e300 }
                ],
                "typingSections": [ { "text": "to\ntype \u00e9", "startTime": 500, "endTime": 900 } ]
                """);

            Assert.That(texts, Is.All.EqualTo(texts[0]));
            // The version, the keyboard, the section and every note.
            Assert.That(texts[0].Count(c => c == '\n'), Is.EqualTo(3 + 8));
            Assert.That(texts[0], Does.Contain($"{Latest - 5_000_000} 22 tap\n"));
        }

        // The hold is on key a from 1 to 2 seconds unless the oddity makes something else of it.
        [TestCase("\"type\":\"hold\",\"catchEnd\":1", "0 10 hold catchEnd=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":0.5", "0 10 hold catchEnd=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":\"false\"", "0 10 hold catchEnd=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchStart\":{\"a\":[1]}", "0 10 hold catchStart=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchStart\":[]", "0 10 hold catchStart=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":123456789012345678901234567890", "0 10 hold catchEnd=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":0", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":-0.0", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":\"\"", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":null", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":true,\"catchEnd\":null", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"CatchEnd\":true", "0 10 hold end=10000000")]
        [TestCase("\"Type\":\"hold\"", "0 10 tap")]
        [TestCase("\"TYPE\":\"hold\"", "0 10 tap")]
        [TestCase("\"type\":\"hold\",\"Type\":\"tap\"", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"tap\",\"type\":\"hold\"", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"type\":null", "0 10 tap")]
        [TestCase("\"type\":[\"hold\"]", "0 10 tap")]
        [TestCase("\"type\":\"hold\",\"EndTime\":9000", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"hold\",\"endTime\":null,\"duration\":3000", "0 10 hold end=30000000")]
        [TestCase("\"type\":\"hold\",\"Key\":\"b\",\"hit\":true,\"Column\":4", "0 10 hold end=10000000")]
        [TestCase("\"type\": /* long */ \"hold\",\"catchEnd\":/**/true", "0 10 hold catchEnd=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"catchEnd\":NaN", "0 10 hold catchEnd=true end=10000000")]
        [TestCase("\"type\":\"hold\",\"\\ud83d\":1", "0 10 hold end=10000000")]
        [TestCase("\"type\":\"\\udE00\"", "0 10 tap")]
        public void AnOddNoteIsReadAlikeInPlaceAndConverted(string odd, string line)
        {
            string[] texts = EveryReadingOf("\"notes\":[{\"key\":\"a\",\"startTime\":1000,\"endTime\":2000," + odd + "}]");

            Assert.That(texts, Is.All.EqualTo("openrt notes " + NotesIdentity.Version + "\nkeyboard\n" + line + "\n"));
        }

        [TestCase("\"notes\":[{\"key\":\"a\",\"time\":1}],\"notes\":[{\"key\":\"s\",\"time\":1}]", "0 11 tap\n", TestName = "of two lists of notes the last counts")]
        [TestCase("\"notes\":[{\"key\":\"a\",\"time\":1}],\"notes\":null", "", TestName = "a list of notes taken back is empty")]
        [TestCase("\"notes\":[{\"key\":\"a\",\"time\":1}],\"Notes\":[]", "0 10 tap\n", TestName = "a list of another spelling is not the notes")]
        [TestCase("\"notes\":[{\"key\":\"a\",\"startTime\":7,\"startTime\":null,\"time\":1},{\"key\":\"s\",\"time\":2}]", "0 10 tap\n10000 11 tap\n", TestName = "a start taken back leaves the time")]
        [TestCase("\"typingSections\":[{\"text\":12,\"startTime\":1,\"endTime\":2}]", "", TestName = "a number is no text to type")]
        [TestCase("\"typingSections\":[{\"text\":\"2027-02-03T04:05:06Z\",\"startTime\":1,\"endTime\":2}]", "0 typing end=10000 text=20:2027-02-03T04:05:06Z\n", TestName = "a date is a text to type")]
        [TestCase("\"typingSections\":[{\"text\":\"go\",\"text\":null,\"startTime\":1,\"endTime\":2}]", "", TestName = "a text taken back is not typed")]
        [TestCase("\"notes\":[],\"typingSections\":[{\"text\":NaN,\"startTime\":1,\"endTime\":2}]", "", TestName = "a bare NaN is no text to type")]
        [TestCase("\"typingSections\":[{\"text\":\"go \\ud83d\",\"startTime\":1,\"endTime\":2}]", "0 typing end=10000 text=3:go \n", TestName = "half an emoji is not typed")]
        [TestCase("\"typingSections\":[{\"text\":\"\\uDE00\\ud83d\\ud83d\\ude00!\",\"startTime\":1,\"endTime\":2}]", "0 typing end=10000 text=1:!\n", TestName = "halves of an emoji beside a whole one are not typed")]
        [TestCase("\"typingSections\":[{\"text\":\"\\\\ud83d\\n\\\"\",\"startTime\":1,\"endTime\":2}]", "0 typing end=10000 text=7:\\ud83d\"\n", TestName = "a backslash before ud83d is typed as it stands")]
        [TestCase("/* 5\" */\"typingSections\":[{\"text\":\"say NaN now\",\"startTime\":1,\"endTime\":2}],/* 5\" */\"x\":NaN", "0 typing end=10000 text=11:say NaN now\n", TestName = "a quote in a comment does not change what is typed")]
        [TestCase("\"x\":NaN,// 5\"\r\n\"typingSections\":[{\"text\":\"to Infinity\",\"startTime\":1,\"endTime\":2}]", "0 typing end=10000 text=11:to Infinity\n", TestName = "a quote in a comment to the end of its line does not change what is typed")]
        [TestCase("\"notes\":[{\"key\":\"a\",\"time\":1}],/*/ \" /*/\"x\":-Infinity // \" */ NaN\n", "0 10 tap\n", TestName = "a bare number after a quote in a comment is still found")]
        [TestCase("\"x\":NaN,\"typingSections\":[{\"text\":\"// a /* b\",\"startTime\":1,\"endTime\":2}],\"y\":NaN", "0 typing end=10000 text=9:// a /* b\n", TestName = "a text that looks like a comment is typed")]
        public void AnOddListIsReadAlikeInPlaceAndConverted(string lists, string lines)
        {
            Assert.That(EveryReadingOf(lists), Is.All.EqualTo("openrt notes " + NotesIdentity.Version + "\nkeyboard\n" + lines));
        }

        [Test]
        public void OnlyTheHalfOfAnEmojiIsLostInTheConversion()
        {
            var (rtm, _) = WriteMap("\"typingSections\":[{\"text\":\"\\ud83d \\ud83d\\ude00!\",\"startTime\":1,\"endTime\":2}]}");

            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, "map.ortm"));

            Assert.That(converted.Map!.Charts.Single().TypingSections.Single().Text, Is.EqualTo("\ufffd \ud83d\ude00!"));
        }

        [Test]
        public void ANullTimeOfATypingSectionIsZeroInPlaceAndRefusedByTheConverter()
        {
            var (rtm, folder) = WriteMap(
                "\"typingSections\":[{\"text\":\"\",\"startTime\":null,\"endTime\":null},{\"text\":\"go\",\"startTime\":500,\"startTime\":null,\"endTime\":900}]}");
            JudgedChart expected = Keyboard(Array.Empty<JudgedNote>(), Section(0, 9_000_000, "go"));

            Assert.That(Of(JudgedChart.From(RtmParser.ReadDetached(RtmParser.ReadArchive(rtm)!.Difficulties.Single())!)), Is.EqualTo(Of(expected)));
            Assert.That(Of(JudgedChart.From(RtmParser.LoadFromDirectory(folder)!.Difficulties.Single())), Is.EqualTo(Of(expected)));
            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, "map.ortm"));
            Assert.That(converted.Errors.Select(error => error.Code), Is.EqualTo(new[] { "ERR_ORTM_IMPORT_TIME_INVALID" }));
        }

        [Test]
        public void AFileThatGoesOnAfterItsEndIsReadNeitherInPlaceNorConverted()
        {
            var (rtm, folder) = WriteMap("\"notes\":[{\"key\":\"a\",\"time\":1}]} rest");

            Assert.That(RtmParser.ReadArchive(rtm)!.Difficulties, Is.Empty);
            Assert.That(RtmParser.LoadFromDirectory(folder)!.Difficulties, Is.Empty);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, "map.ortm")).Succeeded, Is.False);
        }

        // A map as an archive and as an unpacked folder. Its one chart starts with its name and difficulty and goes on with rest.
        private (string Rtm, string Folder) WriteMap(string rest)
        {
            string rtm = Path.Combine(root, "map.rtm");
            string folder = Path.Combine(root, "unpacked");
            using (ZipArchive archive = ZipFile.Open(rtm, ZipArchiveMode.Create))
            {
                Add(archive, "meta.json",
                    """{"songName":"Song","artistName":"Artist","mapper":"Mapper","audioFile":"audio.ogg","bpm":120,"offset":0,"difficulties":[{"name":"Normal","filename":"normal.rtm.json"}]}""");
                Add(archive, "normal.rtm.json", "{\"name\":\"Normal\",\"overallDifficulty\":5," + rest);
                Add(archive, "audio.ogg", "audio");
            }
            ZipFile.ExtractToDirectory(rtm, folder);
            return (rtm, folder);
        }

        // The text of a map's one chart, read from the archive, from an unpacked folder and from the converted copy.
        private string[] EveryReadingOf(string lists)
        {
            var (rtm, folder) = WriteMap(lists + "}");
            OrtmConvertResult converted = OrtmConverter.ConvertRtmToOrtm(rtm, Path.Combine(root, "map.ortm"));
            Assert.That(converted.Succeeded, Is.True, string.Join("; ", converted.Errors));
            JudgedChart[] readings =
            {
                JudgedChart.From(RtmParser.ReadDetached(RtmParser.ReadArchive(rtm)!.Difficulties.Single())!),
                JudgedChart.From(RtmParser.LoadFromDirectory(folder)!.Difficulties.Single()),
                JudgedChart.From(converted.Map!.Charts.Single().Play)
            };
            return readings.Select(chart =>
            {
                Assert.That(NotesIdentity.TryWriteText(chart, out string? text, out _, out string? fault), Is.True, fault);
                return text!;
            }).ToArray();
        }

        private static void Add(ZipArchive archive, string name, string content)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}
