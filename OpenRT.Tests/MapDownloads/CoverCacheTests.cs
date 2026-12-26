using System.Net;
using OpenRT.MapDownloads;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>The cover pictures of listed maps as files: how many are fetched at once, how much is kept, and what failure does.</summary>
    [TestFixture]
    public class CoverCacheTests
    {
        private const int PictureBytes = 1_000;

        private readonly string folder = Path.Combine(Path.GetTempPath(), "openrt-covers-" + Guid.NewGuid().ToString("N"));
        private FakeMapServer server = null!;
        private MapServerClient client = null!;
        private long now;

        [SetUp]
        public void SetUp()
        {
            server = new FakeMapServer();
            now = 1_000;
            client = new MapServerClient(new Uri(FakeMapServer.Address), "1.2.3", allowHttp: false, () => server, networkAvailable: () => true);
        }

        [TearDown]
        public void TearDown()
        {
            client.Dispose();
            server.Dispose();
            if (Directory.Exists(folder)) WindowsFileLock.Retry(() => Directory.Delete(folder, recursive: true));
        }

        private CoverCache Cache(long budget = CoverCache.DefaultBudgetBytes) => new(client, folder, _ => { }, budget, () => now);

        // Puts pictures on the server and returns their hashes.
        private string[] Pictures(int count) => Enumerable.Range(1, count).Select(i =>
        {
            byte[] picture = DownloadWorld.Noise(PictureBytes, i);
            server.Maps[i] = new FakeMap { Number = i, Cover = picture };
            return FakeMapServer.Hash(picture);
        }).ToArray();

        private static void Until(CoverCache cache, Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            cache.Update();
            return condition();
        }, what);

        private static void Fetch(CoverCache cache, params string[] hashes)
        {
            cache.Want(hashes);
            Until(cache, () => hashes.All(h => !cache.IsPending(h)) && cache.Running == 0, "the pictures");
        }

        private string[] Files => Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order().ToArray();

        [Test]
        public void FourPicturesAreFetchedAtOnceAndTheOthersAfterThem()
        {
            var hashes = Pictures(6);
            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.Hold = (0, go.Task);
            using var cache = Cache();

            cache.Want(hashes);
            cache.Update();
            HangGuard.Until(() => server.FileRequests.Count == CoverCache.AtOnce, "four requests");
            // Gives a fifth the time to be asked for, which it must not be.
            Thread.Sleep(100);
            cache.Update();
            Assert.That((cache.Running, server.FileRequests.Count), Is.EqualTo((CoverCache.AtOnce, CoverCache.AtOnce)));

            go.SetResult();
            Until(cache, () => hashes.All(h => cache.PathOf(h) != null), "all six");
        }

        [Test]
        public void TheFolderStaysBelowItsBudgetAndTheLongestUnusedGoFirst()
        {
            var hashes = Pictures(6);
            using var cache = Cache(budget: 4 * PictureBytes);

            for (int i = 0; i < hashes.Length; i++)
            {
                Fetch(cache, hashes[i]);
                // Writes can share a time stamp; the order of use is what is tested.
                File.SetLastWriteTimeUtc(Path.Combine(folder, hashes[i]), new DateTime(2020, 1, 1, 0, 0, i, DateTimeKind.Utc));
            }

            Assert.Multiple(() =>
            {
                Assert.That(Files.Length, Is.LessThanOrEqualTo(4));
                Assert.That(cache.PathOf(hashes[0]), Is.Null);
                Assert.That(cache.PathOf(hashes[5]), Is.Not.Null);
                Assert.That(Files, Is.EqualTo(hashes.Where(h => cache.PathOf(h) != null).Order().ToArray()));
            });
        }

        [Test]
        public void PicturesInViewStayEvenWhenTheyAlonePassTheBudget()
        {
            var hashes = Pictures(4);
            using var cache = Cache(budget: 2 * PictureBytes);

            Fetch(cache, hashes);

            Assert.That(hashes.Select(cache.PathOf), Has.None.Null);
            Assert.That(Files, Is.EqualTo(hashes.Order().ToArray()));
        }

        [Test]
        public void AHalfWrittenPictureOfAnotherWorkerAndAFileThatWentByItselfDoNotStopTheTrim()
        {
            var hashes = Pictures(5);
            using var cache = Cache(budget: 3 * PictureBytes);
            Fetch(cache, hashes[0]);
            Fetch(cache, hashes[1]);
            string half = Path.Combine(folder, new string('a', 64) + ".tmp");
            File.WriteAllBytes(half, new byte[10 * PictureBytes]);
            File.Delete(Path.Combine(folder, hashes[0]));

            foreach (string hash in hashes.Skip(2)) Fetch(cache, hash);

            Assert.That(File.Exists(half), Is.True);
            Assert.That(cache.PathOf(hashes[4]), Is.Not.Null);
            Assert.That(Files.Count(f => f.Length == 64), Is.LessThanOrEqualTo(3));
        }

        [Test]
        public void AHalfWrittenPictureOfAnEarlierRunIsRemoved()
        {
            Directory.CreateDirectory(folder);
            string old = Path.Combine(folder, new string('a', 64) + ".tmp");
            string young = Path.Combine(folder, new string('b', 64) + ".tmp");
            string other = Path.Combine(folder, "notes.txt");
            foreach (string file in new[] { old, young, other }) File.WriteAllBytes(file, new byte[PictureBytes]);
            foreach (string file in new[] { old, other })
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow - TimeSpan.FromDays(2));
            using var cache = Cache(budget: 3 * PictureBytes);

            Fetch(cache, Pictures(1)[0]);

            Assert.That(File.Exists(old), Is.False);
            Assert.That(File.Exists(young), Is.True, "another worker may still write it");
            Assert.That(File.Exists(other), Is.True, "not one of the cache's own");
        }

        [Test]
        public void APictureThatCannotBeRemovedKeepsNoOtherFromGoing()
        {
            if (!OperatingSystem.IsWindows()) Assert.Ignore("Only Windows refuses to delete a file that is open.");
            var hashes = Pictures(3);
            using var cache = Cache(budget: 2 * PictureBytes);
            Fetch(cache, hashes[0]);
            Fetch(cache, hashes[1]);
            File.SetLastWriteTimeUtc(Path.Combine(folder, hashes[0]), new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            using (new FileStream(Path.Combine(folder, hashes[0]), FileMode.Open, FileAccess.Read, FileShare.None))
                Fetch(cache, hashes[2]);

            Assert.That(cache.PathOf(hashes[2]), Is.Not.Null);
            Assert.That(cache.PathOf(hashes[1]), Is.Null, "the next oldest went instead");
        }

        [TestCase(HttpStatusCode.InternalServerError, 0, CoverCache.AgainAfterMs)]
        [TestCase(HttpStatusCode.ServiceUnavailable, 0, CoverCache.AgainAfterMs)]
        [TestCase(HttpStatusCode.TooManyRequests, 60, 60_000)]
        public void APictureTheServerDidNotGiveForAWhileIsAskedForAgain(HttpStatusCode status, int retryAfter, long wait)
        {
            var hashes = Pictures(1);
            bool down = true;
            server.Intercept = _ => down
                ? FakeMapServer.Status(status, retryAfter > 0 ? TimeSpan.FromSeconds(retryAfter) : null)
                : null;
            using var cache = Cache();
            Fetch(cache, hashes);
            Assert.That(cache.PathOf(hashes[0]), Is.Null);
            down = false;

            now += wait - 1;
            int version = cache.Version;
            cache.Want(hashes);
            cache.Update();
            Assert.That((cache.IsPending(hashes[0]), cache.Version), Is.EqualTo((false, version)), "not yet");

            now += 1;
            cache.Update();
            Assert.That(cache.Version, Is.GreaterThan(version), "a screen notices and asks again");
            Fetch(cache, hashes);
            Assert.That(cache.PathOf(hashes[0]), Is.Not.Null);
        }

        [Test]
        public void APictureThatIsNotThereIsNotAskedForAgain()
        {
            server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.NotFound);
            using var cache = Cache();
            string hash = new('e', 64);
            Fetch(cache, hash);
            int asked = server.Requests.Count;

            now += 10 * CoverCache.AgainAfterMs;
            cache.Update();
            cache.Want(new[] { hash });
            cache.Update();

            Assert.That((cache.IsPending(hash), server.Requests.Count), Is.EqualTo((false, asked)));
            cache.ForgetFailures();
            Assert.That(cache.IsPending(hash), Is.True, "but it is when the player asks for another try");
        }
    }
}
