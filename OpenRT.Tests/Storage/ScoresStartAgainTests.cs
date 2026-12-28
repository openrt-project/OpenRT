using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>The first start in a data folder with the database of an earlier build.</summary>
    [TestFixture]
    public class ScoresStartAgainTests
    {
        private string root = null!, data = null!, elsewhere = null!;
        private readonly List<string> told = new();

        [SetUp]
        public void SetUp()
        {
            root = Directory.CreateTempSubdirectory("openrt-scores-again-").FullName;
            data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
            elsewhere = Path.Combine(root, "elsewhere");
            told.Clear();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        // As a killed game leaves them: the last play is in the log beside the database alone.
        private async Task FilesOfAnEarlierBuild(string folder)
        {
            Directory.CreateDirectory(Path.Combine(folder, "Replays"));
            foreach (string file in new[] { "openrt.db.before-schema-8.bak", "Replays/old.ortr" }) File.WriteAllText(Path.Combine(folder, file), file);
            using var open = OpenRtDatabase.Open(Path.Combine(root, "earlier"));
            await new PlayStore(open).UpsertAsync(new PlayRecord { ReplayPath = "Replays/old.ortr", PlayedAtUtc = "2026-12-01T00:00:00Z" });
            foreach (string log in new[] { "", "-wal" }) File.Copy(open.DatabasePath + log, Path.Combine(folder, "openrt.db" + log));
        }

        private Dictionary<string, string> Files() => Directory.GetFiles(data, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => $"{File.GetLastWriteTimeUtc(file):O} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}");

        private OpenRtDatabase Start() => Game.OpenDatabase(data, writable: true, (_, message) => Assert.Fail(message), note: (_, message) =>
        {
            Assert.That(File.Exists(OpenRtDatabase.PathIn(data)), Is.False, "said before the new database is made");
            told.Add(message);
        });

        private async Task<PlaySaveOutcome> StartAndPlay(int seed)
        {
            using var database = Start();
            var plays = new PlayStore(database);
            var (set, chart) = R7RatingFixtures.LaneChart(seed);
            var play = new FinishedPlay(R7RatingFixtures.Play(chart, seed), set, chart, null, Task.FromResult<R7Judgement?>(null));
            var saved = await PlaySaver.SaveAsync(data, plays, play, _ => { });
            using var scanner = new ReplayRepairScanner(data, plays, report: _ => { });
            scanner.ScanOnce();
            Assert.That(plays.CountPlays(), Is.EqualTo(seed), "the plays of this build alone");
            return saved.Outcome;
        }

        [Test]
        public async Task TheFilesOfAnEarlierBuildStayAsTheyAre()
        {
            await FilesOfAnEarlierBuild(data);
            var before = Files();

            Assert.That(await StartAndPlay(1), Is.EqualTo(PlaySaveOutcome.Saved));
            Assert.That(await StartAndPlay(2), Is.EqualTo(PlaySaveOutcome.Saved));

            Assert.That(Files().Where(file => before.ContainsKey(file.Key)), Is.EquivalentTo(before));
            Assert.That(Directory.GetFiles(data, "openrt.db*"), Has.Length.EqualTo(3));
        }

        [Test]
        public async Task TheMessageComesUntilTheNewDatabaseIsMade()
        {
            Game.OpenDatabase(elsewhere, writable: true, (_, _) => { }, note: (_, message) => told.Add(message)).Dispose();
            Assert.That(told, Is.Empty, "a new data folder");

            await FilesOfAnEarlierBuild(data);
            Assert.That(() => Game.OpenDatabase(data, writable: true, (_, _) => { }, note: (_, _) => throw new OperationCanceledException()),
                Throws.InstanceOf<OperationCanceledException>(), "a start that ends while the message is shown");
            Start().Dispose();
            Start().Dispose();
            Assert.That(told, Is.EqualTo(new[] { Texts.Messages.ScoresStartAgain(data) }));
        }

        [Test]
        public async Task LinksInPlaceOfTheFilesKeepNobodyOut([Values] bool theyLeadSomewhere)
        {
            if (theyLeadSomewhere) await FilesOfAnEarlierBuild(elsewhere);
            try
            {
                File.CreateSymbolicLink(Path.Combine(data, "openrt.db"), Path.Combine(elsewhere, "openrt.db"));
                Directory.CreateSymbolicLink(Path.Combine(data, "Replays"), Path.Combine(elsewhere, "Replays"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Ignore("This account may not make links.");
            }

            Assert.That(await StartAndPlay(1), Is.EqualTo(theyLeadSomewhere ? PlaySaveOutcome.Saved : PlaySaveOutcome.ReplayUnsaved));
            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(Directory.Exists(elsewhere), Is.EqualTo(theyLeadSomewhere), "nothing is made where the links lead");
        }
    }
}
