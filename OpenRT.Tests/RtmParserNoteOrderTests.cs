using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;

namespace OpenRT.Tests
{
    /// <summary>
    /// Notes at one time keep the order of the chart file: the rating reads a chord's keys in that order,
    /// and a different order gives a different rating.
    /// </summary>
    [TestFixture]
    public class RtmParserNoteOrderTests
    {
        private string root = "";

        private const string Meta = "{ 'bpm': 120, 'difficulties': [ { 'name': 'Normal', 'filename': 'n.rtm.json' } ] }";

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

        // Many notes per time, keys in reverse alphabetical order, so an unstable sort would reorder them.
        private static string DifficultyJson()
        {
            var notes = Enumerable.Range(0, 60)
                .SelectMany(i => "zyxwvutsrqponmlkjihgfedcba".Select(key => "{ 'time': " + (1000 + i * 250) + ", 'key': '" + key + "', 'type': 'tap' }"));
            return "{ 'name': 'Normal', 'overallDifficulty': 5, 'notes': [" + string.Join(",", notes) + "], 'typingSections': [] }";
        }

        private static void AssertFileOrder(BeatmapDifficulty difficulty)
        {
            string keys = string.Concat(difficulty.Notes.Take(26).Select(n => n.Key));
            Assert.That(keys, Is.EqualTo("zyxwvutsrqponmlkjihgfedcba"));

            for (int at = 0; at < difficulty.Notes.Count; at += 26)
            {
                Assert.That(string.Concat(difficulty.Notes.Skip(at).Take(26).Select(n => n.Key)), Is.EqualTo(keys), $"notes at index {at}");
            }
        }

        [Test]
        public void FolderSetKeepsTheFileOrderOfNotesAtOneTime()
        {
            string dir = Path.Combine(root, "set");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "meta.json"), Meta);
            File.WriteAllText(Path.Combine(dir, "n.rtm.json"), DifficultyJson());

            var set = RtmParser.LoadFromDirectory(dir)!;

            AssertFileOrder(set.Difficulties.Single());
        }

        [Test]
        public void ArchiveSetKeepsTheFileOrderOfNotesAtOneTime()
        {
            string path = Path.Combine(root, "set.rtm");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var (name, content) in new[] { ("meta.json", Meta), ("n.rtm.json", DifficultyJson()) })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(content);
                }
            }

            var set = RtmParser.ReadArchive(path)!;
            var difficulty = set.Difficulties.Single();
            Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);

            AssertFileOrder(difficulty);
        }
    }
}
