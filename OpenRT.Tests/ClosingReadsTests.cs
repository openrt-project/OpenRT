using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Storage;
using OpenRT.Tests.Library;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// A closing game leaves its database open until every read of it that has begun is over, and begins no other. The rating
    /// read under way has its test in <c>R7GameTests</c>, the plays of the Music screen in <c>MusicPlayerTests</c>.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ClosingReadsTests
    {
        private TestLibraryFolder folder = null!;
        private LibraryGameRig rig = null!;

        [SetUp]
        public void SetUp()
        {
            folder = new TestLibraryFolder();
            rig = new LibraryGameRig(folder.Root);
        }

        [TearDown]
        public void TearDown()
        {
            rig.Dispose();
            folder.Dispose();
        }

        [Test]
        public void TheLibraryIsReadToTheEndOfASongBeforeTheDatabaseCloses()
        {
            folder.Rtm("one", "One");
            using var read = new HeldRead(rig);
            rig.Get<SongLibrary>("songLibrary").Dispose();
            rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store) { Reading = _ => read.Run() });

            rig.Call("DiscoverBeatmaps");

            AssertClosingWaitsFor(read);
        }

        [Test]
        public void TheSummaryOfTheProfilePageIsReadBeforeTheDatabaseCloses()
        {
            using var read = new HeldRead(rig);
            rig.Get<ProfileScreen>("profileScreen").Dispose();
            var page = new ProfileScreen(new ProfileScreenEnvironment
            {
                LoadSummary = (_, _) => Task.Run(() =>
                {
                    read.Run();
                    return ProfileScenes.Empty().Summary!;
                })
            });
            rig.Set("profileScreen", page);

            page.Open(KeymodeKey.Typing);

            AssertClosingWaitsFor(read);
        }

        [Test]
        public void WhatIsConvertedIsReadBeforeTheDatabaseCloses()
        {
            using var read = new HeldRead(rig);
            rig.Get<OrtmConversionWorker>("ortmConversionWorker").Dispose();
            var worker = new OrtmConversionWorker(folder.Root, rig.Store);
            rig.Set("ortmConversionWorker", worker);

            // The worker goes through the songs in the same step in which it reads what is converted.
            IEnumerable<BeatmapSet> Songs()
            {
                read.Run();
                yield break;
            }
            Task starting = Task.Run(() => worker.Start(Songs()));

            AssertClosingWaitsFor(read);
            HangGuard.Wait("the start of the conversion to end", starting);
        }

        [Test]
        public void NoRatingIsReadOnceTheGameHasClosed()
        {
            int reads = 0;
            rig.Set("ratingReader", (Func<PlayStore, KeymodeKey, double?>)((_, _) =>
            {
                Interlocked.Increment(ref reads);
                return null;
            }));
            rig.Game.Dispose();

            // As a save does that took longer than closing waits for it.
            rig.Call("PlaysChanged");

            HangGuard.Wait("the rating reads to end", rig.Get<List<Task>>("ratingReads").ToArray());
            Assert.That(reads, Is.Zero);
        }

        [Test]
        public void ARatingReadThatHasNotBegunWhenTheGameClosesIsLeftOut()
        {
            int reads = 0;
            rig.Set("ratingReader", (Func<PlayStore, KeymodeKey, double?>)((_, _) =>
            {
                Interlocked.Increment(ref reads);
                return null;
            }));
            Task? waiting = null;
            rig.Set("startRatingRead", (Func<Action, Task>)(read => waiting = new Task(read)));
            rig.Call("PlaysChanged");
            Task closing = Task.Run(rig.Game.Dispose);
            HangGuard.Until(() => rig.Get<bool>("ratingReadsEnded") || closing.IsCompleted, "closing to reach the rating reads");

            // As a busy thread pool does, which gets to the read only now.
            waiting!.Start(TaskScheduler.Default);

            HangGuard.Wait("the read to be over", waiting);
            HangGuard.Wait("the game to close", closing);
            Assert.That(reads, Is.Zero);
        }

        private void AssertClosingWaitsFor(HeldRead read)
        {
            HangGuard.Wait(read.Begun, "the read to begin");
            Task closing = Task.Run(rig.Game.Dispose);
            bool closedEarly = closing.Wait(TimeSpan.FromMilliseconds(500));
            read.GoOn.Set();
            HangGuard.Wait("the game to close", closing);
            HangGuard.Wait(read.Over, "the read to end");

            Assert.Multiple(() =>
            {
                Assert.That(closedEarly, Is.False, "the game closed while the read was under way");
                Assert.That(read.FoundTheDatabaseOpen, Is.True, "the database was closed under the read");
            });
        }

        /// <summary>A read of the game's database that begins and then waits for the test to let it go on.</summary>
        private sealed class HeldRead(LibraryGameRig rig) : IDisposable
        {
            public ManualResetEventSlim Begun { get; } = new();
            public ManualResetEventSlim GoOn { get; } = new();
            public ManualResetEventSlim Over { get; } = new();
            public bool FoundTheDatabaseOpen { get; private set; }

            public void Run()
            {
                Begun.Set();
                HangGuard.Wait(GoOn, "the test to let the read go on");
                try
                {
                    using var connection = rig.Store.Database.CreateConnection();
                    FoundTheDatabaseOpen = true;
                }
                catch (ObjectDisposedException)
                {
                    FoundTheDatabaseOpen = false;
                }
                Over.Set();
            }

            public void Dispose()
            {
                // Also when the test ended early: a read left waiting would shorten the limits of the tests after it.
                GoOn.Set();
                Begun.Dispose();
                GoOn.Dispose();
                Over.Dispose();
            }
        }
    }
}
