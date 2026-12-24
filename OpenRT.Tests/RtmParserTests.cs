using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Recording;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RtmParserTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        private static string Difficulty(string name, string notes = "", string extra = "") =>
            "{ 'name': '" + name + "', 'overallDifficulty': 5, " + extra + " 'notes': [" + notes + "], 'typingSections': [] }";

        private string WriteSet(string folderName, string metaJson, params (string File, string Json)[] difficulties)
        {
            string dir = Path.Combine(root, folderName);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "meta.json"), metaJson);
            foreach (var (file, json) in difficulties)
            {
                File.WriteAllText(Path.Combine(dir, file), json);
            }
            return dir;
        }

        private static void WriteArchive(string path, params (string Name, string Content)[] entries)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        [Test]
        public void ADifficultyOfAFolderSetListedWithoutNotesIsReadFromItsFolder()
        {
            string dir = WriteSet("listed", "{ 'difficulties': [ { 'filename': 'a.rtm.json' }, { 'filename': 'b.rtm.json' } ] }",
                ("a.rtm.json", Difficulty("Same", "{ 'key': 'a', 'time': 1000, 'type': 'tap' }")),
                ("b.rtm.json", Difficulty("Same", "{ 'key': 's', 'time': 2000, 'type': 'tap' }, { 'key': 'd', 'time': 3000, 'type': 'tap' }")));
            var set = RtmParser.LoadFromDirectory(dir)!;
            foreach (var listed in set.Difficulties)
            {
                listed.Notes.Clear();
                listed.IsLoaded = false;
            }

            var second = set.Difficulties[1];

            Assert.That(RtmParser.LoadDifficulty(second), Is.True);
            Assert.That(second.Notes.Select(n => n.Key), Is.EqualTo(new[] { "s", "d" }), "the place in the set tells twins apart");

            File.Delete(Path.Combine(dir, "a.rtm.json"));
            File.Delete(Path.Combine(dir, "b.rtm.json"));
            Assert.That(RtmParser.LoadDifficulty(set.Difficulties[0]), Is.False);
        }

        [Test]
        public void NotesReadFromAnEditedFolderAreNotTheListedCharts()
        {
            string dir = WriteSet("edited", "{ 'difficulties': [ { 'filename': 'a.rtm.json' } ] }",
                ("a.rtm.json", Difficulty("Hard", "{ 'key': 'a', 'time': 1000, 'type': 'tap' }")));
            var set = RtmParser.LoadFromDirectory(dir)!;
            var listed = set.Difficulties.Single();
            string identity = ChartHashResolver.Resolve(set, listed)!;
            listed.Notes.Clear();
            listed.IsLoaded = false;
            File.WriteAllText(Path.Combine(dir, "a.rtm.json"), Difficulty("Hard", "{ 'key': 's', 'time': 2000, 'type': 'tap' }"));

            var read = RtmParser.ReadDetached(listed)!;

            Assert.That(read.ChartHash, Is.Not.Empty.And.Not.EqualTo(identity), "a replay of the old notes must not take these");
            Assert.That(listed.ChartHash, Is.EqualTo(identity), "reading a copy leaves the listed chart alone");

            Assert.That(RtmParser.LoadDifficulty(listed), Is.True);
            Assert.That(listed.ChartHash, Is.EqualTo(read.ChartHash), "a loaded chart is named by the notes it holds");
        }

        [Test]
        public void TimingPointsComeFromMetaJsonInMilliseconds()
        {
            // `time` is in seconds; an `offset` in milliseconds takes precedence over it.
            string dir = WriteSet("set", @"{ 'bpm': 205, 'offset': 18780, 'timingPoints': [
                    { 'time': 18.78, 'bpm': 205.015, 'timeSignature': [4, 4] },
                    { 'time': 1.5, 'offset': 1600, 'bpm': 100, 'timeSignature': [3, 4] } ],
                'difficulties': [ { 'name': 'Normal', 'filename': 'n.rtm.json' } ] }",
                ("n.rtm.json", Difficulty("Normal")));

            var diff = RtmParser.LoadFromDirectory(dir)!.Difficulties.Single();

            Assert.That(diff.TimingPoints.Select(p => p.Time), Is.EqualTo(new[] { ChartTime.FromMilliseconds(1600), ChartTime.FromMilliseconds(18780) }));
            Assert.That(diff.TimingPoints[0].Bpm, Is.EqualTo(100.0));
            Assert.That(diff.TimingPoints[0].TimeSignature, Is.EqualTo(new[] { 3, 4 }));
        }

        [Test]
        public void WithoutTimingPointsTheBeatGridStartsAtTheMetaOffset()
        {
            string dir = WriteSet("set", "{ 'bpm': 150, 'offset': 250 }", ("n.rtm.json", Difficulty("Normal")));

            var point = RtmParser.LoadFromDirectory(dir)!.Difficulties.Single().TimingPoints.Single();

            Assert.That(point.Time, Is.EqualTo(ChartTime.FromMilliseconds(250)));
            Assert.That(point.Bpm, Is.EqualTo(150.0));
        }

        [Test]
        public void DifficultiesFollowMetaOrderAndIgnoreUnlistedFiles()
        {
            string dir = WriteSet("set", @"{ 'difficulties': [
                    { 'name': 'Hard', 'filename': 'b-Hard.rtm.json' },
                    { 'name': 'Easy', 'filename': 'a-Easy.rtm.json' } ] }",
                ("a-Easy.rtm.json", Difficulty("Easy")),
                ("b-Hard.rtm.json", Difficulty("Hard")),
                ("stale.rtm.json", Difficulty("Stale")));

            var names = RtmParser.LoadFromDirectory(dir)!.Difficulties.Select(d => d.Name);

            Assert.That(names, Is.EqualTo(new[] { "Hard", "Easy" }));
        }

        [Test]
        public void WithoutAListEveryDifficultyFileLoadsInNameOrder()
        {
            string dir = WriteSet("set", "{ }",
                ("b-Hard.rtm.json", Difficulty("Hard")),
                ("a-Easy.rtm.json", Difficulty("Easy")));

            var names = RtmParser.LoadFromDirectory(dir)!.Difficulties.Select(d => d.Name);

            Assert.That(names, Is.EqualTo(new[] { "Easy", "Hard" }));
        }

        [Test]
        public void FileNamesInAChartCannotReachOutsideItsFolder()
        {
            File.WriteAllText(Path.Combine(root, "outside.rtm.json"), Difficulty("Outside"));
            File.WriteAllText(Path.Combine(root, "outside.jpg"), "not an image");
            string dir = WriteSet("set", @"{ 'backgroundFiles': ['../outside.jpg'],
                    'difficulties': [ { 'name': 'Outside', 'filename': '../outside.rtm.json' } ] }",
                ("inside.rtm.json", Difficulty("Inside")));

            var set = RtmParser.LoadFromDirectory(dir)!;

            Assert.That(set.Difficulties.Select(d => d.Name), Is.EqualTo(new[] { "Inside" }));
            Assert.That(set.BackgroundFilePath, Is.Null);
        }

        [Test]
        public void CatchNotesHitsoundsAndLayersAreRead()
        {
            string notes = @"
                { 'key': 'a', 'time': 100, 'type': 'catch' },
                { 'key': 'u', 'startTime': 200, 'endTime': 900, 'type': 'hold', 'catchEnd': true, 'layer': 'layer2',
                  'hitsound': { 'sampleSet': 'drum',
                                'start': { 'volume': 50, 'sounds': { 'hitnormal': true } },
                                'hold': { 'volume': 10, 'loop': 'drum' },
                                'end': { 'volume': 40, 'sounds': { 'hitfinish': true } } } },
                { 'key': 'o', 'time': 300, 'type': 'tap', 'layer': 'layer1',
                  'hitsound': { 'sampleSet': 'soft', 'volume': 30, 'sounds': { 'hitclap': true } } }";
            string dir = WriteSet("set", "{ }", ("n.rtm.json", Difficulty("Normal", notes)));

            var parsed = RtmParser.LoadFromDirectory(dir)!.Difficulties.Single().Notes;

            Assert.That(parsed.Select(n => n.Type), Is.EqualTo(new[] { NoteType.Catch, NoteType.Hold, NoteType.Tap }));
            var hold = parsed[1];
            Assert.That(hold.CatchEnd, Is.True);
            Assert.That(hold.CatchStart, Is.False);
            Assert.That(hold.Layer, Is.EqualTo("layer2"));
            Assert.That(hold.Hitsound!.Start!.Sounds!.HitNormal, Is.True);
            Assert.That(hold.Hitsound.Hold!.Loop, Is.EqualTo("drum"));
            Assert.That(hold.Hitsound.End!.Volume, Is.EqualTo(40.0));
            var tap = parsed[2];
            Assert.That(tap.Hitsound!.SampleSet, Is.EqualTo("soft"));
            Assert.That(tap.Hitsound.Volume, Is.EqualTo(30.0));
            Assert.That(tap.Hitsound.Sounds!.HitClap, Is.True);
        }

        [Test]
        public void AnUnreadableDifficultyDoesNotDropTheOthers()
        {
            string dir = WriteSet("set", "{ }",
                ("a.rtm.json", "{ 'name': 'Broken', 'notes': [ "),
                ("b.rtm.json", Difficulty("Fine")));

            var names = RtmParser.LoadFromDirectory(dir)!.Difficulties.Select(d => d.Name);

            Assert.That(names, Is.EqualTo(new[] { "Fine" }));
        }

        [Test]
        public void EachDifficultyUsesItsOwnBackgroundOrTheSets()
        {
            string dir = WriteSet("set", @"{ 'backgroundFiles': ['bg1.jpg'], 'difficulties': [
                    { 'name': 'A', 'filename': 'a.rtm.json' }, { 'name': 'B', 'filename': 'b.rtm.json' } ] }",
                ("a.rtm.json", Difficulty("A", extra: "'bgFile': 'bg2.jpg',")),
                ("b.rtm.json", Difficulty("B", extra: "'bgFile': 'missing.jpg',")));
            File.WriteAllText(Path.Combine(dir, "bg1.jpg"), "1");
            File.WriteAllText(Path.Combine(dir, "bg2.jpg"), "2");

            var set = RtmParser.LoadFromDirectory(dir)!;

            Assert.That(Path.GetFileName(set.Difficulties[0].BackgroundFilePath), Is.EqualTo("bg2.jpg"));
            Assert.That(Path.GetFileName(set.Difficulties[1].BackgroundFilePath), Is.EqualTo("bg1.jpg"));
        }

        [Test]
        public void AnArchiveIsExtractedOnceAndAgainAfterItChanges()
        {
            string archive = Path.Combine(root, "set.rtm");
            WriteArchive(archive, ("meta.json", "{ 'songName': 'Song' }"), ("n.rtm.json", Difficulty("Normal")));
            string songs = Path.Combine(root, "Songs");

            string dir = RtmParser.ExtractArchive(archive, songs)!;
            string meta = Path.Combine(dir, "meta.json");
            File.WriteAllText(meta, "{ 'songName': 'Edited' }");

            RtmParser.ExtractArchive(archive, songs);
            Assert.That(File.ReadAllText(meta), Does.Contain("Edited"), "an unchanged archive is not extracted again");

            File.SetLastWriteTimeUtc(archive, File.GetLastWriteTimeUtc(archive).AddMinutes(1));
            var set = RtmParser.LoadFromArchive(archive, songs)!;
            Assert.That(set.Meta.SongName, Is.EqualTo("Song"));
            Assert.That(set.Difficulties.Single().Name, Is.EqualTo("Normal"));
        }

        [Test]
        public void AnArchiveEntryOutsideItsFolderIsRejected()
        {
            string archive = Path.Combine(root, "evil.rtm");
            WriteArchive(archive, ("meta.json", "{ }"), ("../../escaped.txt", "x"));

            string? dir = RtmParser.ExtractArchive(archive, Path.Combine(root, "Cache", "Songs"));

            Assert.That(dir, Is.Null);
            Assert.That(File.Exists(Path.Combine(root, "escaped.txt")), Is.False);
            Assert.That(File.Exists(Path.Combine(root, "Cache", "escaped.txt")), Is.False);
        }

        [Test]
        public void LoadAllImportsArchivesFromTheBeatmapsFolder()
        {
            Directory.CreateDirectory(Path.Combine(root, "Beatmaps"));
            WriteArchive(Path.Combine(root, "Beatmaps", "abc_Song.rtm"),
                ("meta.json", "{ 'songName': 'Song' }"), ("n.rtm.json", Difficulty("Normal")));
            File.WriteAllText(Path.Combine(root, "Beatmaps", "notes.txt"), "not a chart");

            var sets = ChartLibrary.LoadAll(root);

            Assert.That(sets.Single().Meta.SongName, Is.EqualTo("Song"));
            Assert.That(Path.GetFileName(sets[0].ArchivePath), Is.EqualTo("abc_Song.rtm"), "read in place, not extracted");
            Assert.That(Directory.Exists(Path.Combine(root, "Cache", "Songs", "abc_Song")), Is.False);
        }
    }
}
