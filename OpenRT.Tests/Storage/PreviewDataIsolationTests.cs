using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public class PreviewDataIsolationTests
    {
        private string root = "";
        private string? previousDataDirOverride;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-preview-iso-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            previousDataDirOverride = Environment.GetEnvironmentVariable(UserStorage.OverrideVariable);
        }

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(UserStorage.OverrideVariable, previousDataDirOverride);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        [Test]
        public void LoadWithoutBeatmapsReturnsSamplesWithoutFallingBackToUserStorage()
        {
            string userRoot = Path.Combine(root, "user-storage");
            WriteArchive(Path.Combine(userRoot, "Beatmaps"), "ambient-UserSong.rtm", "ambient", "Ambient User Song");
            Environment.SetEnvironmentVariable(UserStorage.OverrideVariable, userRoot);

            Assert.That(UserStorage.Resolve(AppContext.BaseDirectory).Root, Is.EqualTo(Path.GetFullPath(userRoot)));

            string isolatedRoot = Path.Combine(root, "isolated-empty");
            Directory.CreateDirectory(isolatedRoot);

            var data = PreviewData.Load(images: null, isolatedRoot);
            var samples = PreviewData.Samples();

            Assert.That(data.IsLibrary, Is.False);
            Assert.That(data.Charts, Is.EqualTo(samples.Charts));
            Assert.That(data.Charts.Select(c => c.Title), Does.Not.Contain("Ambient User Song"));
            Assert.That(Directory.Exists(Path.Combine(userRoot, "Cache")), Is.False);
            Assert.That(Directory.Exists(ChartLibrary.MediaDirectory(isolatedRoot)), Is.False);
        }

        [Test]
        public void LoadReadsOnlyIsolatedRootAndExtractsMediaStrictlyInsideIsolatedRoot()
        {
            string userRoot = Path.Combine(root, "user-storage");
            WriteArchive(Path.Combine(userRoot, "Beatmaps"), "ambient-UserSong.rtm", "ambient", "Ambient User Song");
            Environment.SetEnvironmentVariable(UserStorage.OverrideVariable, userRoot);

            string isolatedRoot = Path.Combine(root, "isolated-with-charts");
            WriteArchive(Path.Combine(isolatedRoot, "Beatmaps"), "iso-IsolatedSong.rtm", "iso", "Isolated Song");

            var data = PreviewData.Load(images: null, isolatedRoot);

            Assert.That(data.IsLibrary, Is.True);
            Assert.That(data.Charts, Has.Count.EqualTo(1));

            var chart = data.Charts[0];
            Assert.That(chart.Title, Is.EqualTo("Isolated Song"));
            Assert.That(chart.BackgroundPath, Is.Not.Null);
            Assert.That(File.Exists(chart.BackgroundPath!), Is.True);

            string expectedMediaRoot = Path.GetFullPath(ChartLibrary.MediaDirectory(isolatedRoot)) + Path.DirectorySeparatorChar;
            Assert.That(Path.GetFullPath(chart.BackgroundPath!).StartsWith(expectedMediaRoot, StringComparison.Ordinal), Is.True);
            Assert.That(File.Exists(Path.Combine(isolatedRoot, "Cache", "Media", "iso", "bg.jpg")), Is.True);
            Assert.That(File.Exists(Path.Combine(isolatedRoot, "Cache", "Media", "iso", "audio.mp3")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(userRoot, "Cache")), Is.False);
        }

        private static string WriteArchive(string folder, string fileName, string mapsetId, string title)
        {
            string path = Path.Combine(folder, fileName);
            Directory.CreateDirectory(folder);

            string meta = $$"""
                {
                  "mapsetId": "{{mapsetId}}",
                  "songName": "{{title}}",
                  "artistName": "Test Artist",
                  "mapper": "Test Mapper",
                  "audioFile": "audio.mp3",
                  "backgroundFiles": ["bg.jpg"],
                  "timingPoints": [{ "time": 0.5, "bpm": 120 }],
                  "difficulties": [{ "name": "Hard", "filename": "song-Hard.rtm.json" }]
                }
                """;
            const string difficulty = """
                {
                  "name": "Hard",
                  "overallDifficulty": 7,
                  "starRating": 4.5,
                  "notes": [
                    { "key": "a", "time": 1000, "type": "tap" },
                    { "key": "s", "startTime": 2000, "endTime": 2600, "type": "hold" }
                  ],
                  "typingSections": [
                    { "text": "hello", "startTime": 3000, "endTime": 3800 }
                  ]
                }
                """;

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            WriteEntry(zip, "meta.json", meta);
            WriteEntry(zip, "song-Hard.rtm.json", difficulty);
            WriteEntry(zip, "audio.mp3", "not really audio");
            WriteEntry(zip, "bg.jpg", "not really an image");
            return path;
        }

        private static void WriteEntry(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}