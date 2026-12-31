using NUnit.Framework;
using OpenRT.Library.OsuLazer;
using Realms;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>When the game looks at osu!'s library in its menus, when it reads, and when it asks for a scan. The time is made up.</summary>
    [TestFixture]
    public class LazerWatchTests
    {
        private LazerGameFolder game = null!;
        private LazerWatch watch = null!;
        private TimeSpan now;
        private bool beingRead;

        [SetUp]
        public void SetUp()
        {
            game = new LazerGameFolder();
            game.Osu.Save(game.Set(1, "A"), game.Set(2, "B"));
            game.Start();
            now = TimeSpan.FromHours(1);
            beingRead = false;
            Watch();
        }

        [TearDown]
        public void TearDown()
        {
            watch.Dispose();
            game.Dispose();
        }

        private void Watch() => watch = new LazerWatch(game.Songs, game.Lazer, () => beingRead, () => now);

        // Looks as often as the game does in this time, and says whether a scan was asked for.
        private bool Wait(TimeSpan time, bool numberShown = false)
        {
            for (TimeSpan end = now + time; now < end;)
            {
                now += LazerWatch.Every;
                if (numberShown) game.Lazer.WantCount();
                watch.Step();
                if (watch.TakeScanDue()) return true;
            }
            return false;
        }

        private static readonly TimeSpan AFewSeconds = TimeSpan.FromSeconds(5);

        private void SwitchedOnAndRead()
        {
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B"));
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(1), "nothing has changed, so nothing is read");
        }

        [Test]
        public void ASetThatOsuBringsInIsThereWithinSeconds()
        {
            SwitchedOnAndRead();

            game.Osu.Save(game.Set(3, "C"));
            game.Read.Clear();

            Assert.That(Wait(AFewSeconds), Is.True);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B C"));
            Assert.That(game.Read, Is.EqualTo(new[] { LazerSongFiles.PlaceOf(game.Osu.Folder, LazerTestLibrary.IdOf(3)) }), "only what changed is read");
            Assert.That(game.Readings, Has.Count.EqualTo(2), "the scan takes what the watch has read");
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(2));
        }

        [Test]
        public void ASetDeletedInOsuGoesWithinSeconds()
        {
            SwitchedOnAndRead();
            game.Osu.Remove(1);

            Assert.That(Wait(AFewSeconds), Is.True);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("B"));
            Assert.That(game.Songs.LastScanWhole, Is.True, "it is gone for good");
        }

        [Test]
        public void AChangeThatIsNoSongIsReadOnceAndAsksForNoScan()
        {
            SwitchedOnAndRead();
            using (Realm realm = game.Osu.Open())
                realm.Write(() => realm.DynamicApi.CreateObject("Score", (Guid?)Guid.NewGuid()));

            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(2));
        }

        [Test]
        public void WhileOsuSavesOnAndOnTheReadingWaitsButNotForEver()
        {
            SwitchedOnAndRead();
            int seconds = 0;
            for (bool due = false; !due; seconds++)
            {
                Assert.That(seconds, Is.LessThan(30));
                game.Osu.Save(game.Set(3 + seconds, "C" + seconds));
                now += LazerWatch.Every;
                watch.Step();
                due = watch.TakeScanDue();
            }

            Assert.That(seconds, Is.EqualTo(1 + (int)LazerPace.LongestWaitForQuiet.TotalSeconds));
            Assert.That(game.Readings, Has.Count.EqualTo(2));
        }

        [Test]
        public void NothingIsReadDuringAPlayAndTheChangeIsThereAfterIt()
        {
            SwitchedOnAndRead();
            game.Songs.Pause();
            game.Osu.Save(game.Set(3, "C"));

            Assert.That(Wait(TimeSpan.FromMinutes(5)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(1));

            game.Songs.Resume();
            Assert.That(Wait(AFewSeconds), Is.True);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B C"));
        }

        [Test]
        public void APlayThatBeginsEndsTheReading()
        {
            bool hangs = false;
            game.Start(program: () => hangs ? LazerStandIn.That(LazerStandIn.Hangs) : LazerStandIn.TheGame());
            Watch();
            SwitchedOnAndRead();
            game.Osu.Save(game.Set(3, "C"));
            hangs = true;
            var looking = Task.Run(() => Wait(AFewSeconds));
            using var process = LazerStandIn.HangingBelow(game.Osu.WorkFolder);

            game.Songs.Pause();

            Assert.That(process.WaitForExit(HangGuard.Limit), Is.True);
            HangGuard.Wait("the look to end", looking);
            Assert.That(looking.Result, Is.False);
            hangs = false;
            game.Songs.Resume();
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.True, "the change is found after the play");
        }

        [Test]
        public void NothingIsAskedWhileAScanRuns()
        {
            SwitchedOnAndRead();
            game.Osu.Save(game.Set(3, "C"));
            beingRead = true;
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(1));

            beingRead = false;
            Assert.That(Wait(AFewSeconds), Is.True);
        }

        [Test]
        public void ALibraryThatGoesAwayAndComesBackIsNoticed()
        {
            SwitchedOnAndRead();
            game.Unplug();
            Assert.That(Wait(AFewSeconds), Is.True);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.Empty);
            Assert.That(game.Lazer.Status.IsAway, Is.True);
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);

            game.PlugIn();
            Assert.That(Wait(AFewSeconds), Is.True);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B"));
        }

        [Test]
        public void ADatabaseThatIsMissingForAMomentHidesNothing()
        {
            SwitchedOnAndRead();
            string aside = game.Osu.Database + ".aside";
            File.Move(game.Osu.Database, aside);
            now += LazerWatch.Every;
            watch.Step();
            File.Move(aside, game.Osu.Database);

            Assert.That(Wait(AFewSeconds), Is.False);
        }

        [Test]
        public void ADamagedDatabaseIsTriedAgainLessAndLessOftenAndTheSongsStay()
        {
            SwitchedOnAndRead();
            byte[] good = File.ReadAllBytes(game.Osu.Database);
            byte[] bad = [.. good];
            Array.Fill(bad, (byte)0xEE, LiveDatabase.HeaderBytes, bad.Length - LiveDatabase.HeaderBytes);
            File.WriteAllBytes(game.Osu.Database, bad);

            Assert.That(Wait(AFewSeconds), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(2));
            Assert.That(game.Lazer.Status.Trouble, Is.EqualTo(LazerOutcome.Unreadable));
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(3));
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(3));
            Assert.That(Wait(TimeSpan.FromMinutes(1.1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(4));
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B"));

            File.WriteAllBytes(game.Osu.Database, good);
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.True, "a library that is well again is read at once");
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B"));
            Assert.That(game.Lazer.Status.Trouble, Is.Null);
            Assert.That(game.Songs.LastScanWhole, Is.True);
        }

        [Test]
        public void AVersionThatCannotBeReadIsAskedOnce()
        {
            game.Dispose();
            game = new LazerGameFolder();
            game.Osu.Classes["BeatmapSet"].RemoveAll(field => field.Name == "Protected");
            using (game.Osu.Open())
            {
            }
            game.Start();
            Watch();
            game.SwitchOn();
            Assert.That(game.Titles(), Is.Empty);
            Assert.That(game.Lazer.Status.Trouble, Is.EqualTo(LazerOutcome.OtherLayout));

            Assert.That(Wait(TimeSpan.FromHours(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(1));
        }

        [Test]
        public void SwitchedOffOnlyTheNumberOfSongsIsReadAndOnlyWhenItIsWanted()
        {
            Assert.That(Wait(AFewSeconds), Is.False);
            Assert.That(game.Lazer.Status.IsFound, Is.True, "the settings know that there is a library");
            Assert.That(game.Readings, Is.Empty);

            Assert.That(Wait(TimeSpan.FromMinutes(1), numberShown: true), Is.False);
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(2));
            Assert.That(game.Readings.Single().Songs!.Changed, Is.Empty);
            Assert.That(game.Titles(), Is.Empty);

            game.Osu.Save(game.Set(3, "C"));
            Assert.That(Wait(TimeSpan.FromMinutes(1)), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(1), "nobody looks at the number any more");
            Assert.That(Wait(AFewSeconds, numberShown: true), Is.False);
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(3));
        }

        [Test]
        public void ALibraryThatIsOffIsCountedAgainOnceItIsBack()
        {
            Wait(AFewSeconds, numberShown: true);
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(2));
            string aside = game.Osu.Database + ".aside";
            File.Move(game.Osu.Database, aside);
            Wait(AFewSeconds, numberShown: true);
            Assert.That(game.Lazer.Status.Songs, Is.Null);

            File.Move(aside, game.Osu.Database);
            Wait(AFewSeconds, numberShown: true);
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(2));
        }

        // ---------------------------------------------------------------- copies that fail

        // Following the songs, or counting them for the settings while they are off.
        private void Begin(bool counting)
        {
            if (counting) Wait(AFewSeconds, numberShown: true);
            else SwitchedOnAndRead();
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(2));
            game.Readings.Clear();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WithoutRoomForTheCopyItIsTriedLessAndLessOften(bool counting)
        {
            Begin(counting);
            // No folder can be made below a file, as on a full drive.
            Directory.Delete(game.Osu.WorkFolder, recursive: true);
            File.WriteAllText(game.Osu.WorkFolder, "");
            game.Osu.Save(game.Set(3, "C"));

            Assert.That(Wait(TimeSpan.FromMinutes(10), counting), Is.False);
            Assert.That(game.Readings, Has.Count.EqualTo(4), "at once, and then after one, two and four minutes");
            Assert.That(game.Readings.Select(reading => reading.Outcome), Has.All.EqualTo(LazerOutcome.Unreadable));

            File.Delete(game.Osu.WorkFolder);
            game.Osu.Save(game.Set(4, "D"));
            Assert.That(Wait(AFewSeconds, counting), Is.EqualTo(!counting), "a change is a reason to try at once");
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(4));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WhileOsuIsBusyTheTriesTakeASmallPartOfTheTime(bool counting)
        {
            bool busy = false;
            game.Start(pause: () => now += TimeSpan.FromMilliseconds(LiveDatabase.PauseMs), copied: _ =>
            {
                if (busy) File.AppendAllBytes(game.Osu.Database, [0]);
            });
            Watch();
            Begin(counting);
            game.Osu.Save(game.Set(3, "C"));
            byte[] good = File.ReadAllBytes(game.Osu.Database);
            busy = true;

            Assert.That(Wait(TimeSpan.FromMinutes(10), counting), Is.False);
            Assert.That(game.Readings.Select(reading => reading.Outcome), Has.All.EqualTo(LazerOutcome.Busy));
            Assert.That(game.Readings, Has.Count.InRange(10, 26), "a try takes about five seconds, and the rest after it four times that");

            busy = false;
            File.WriteAllBytes(game.Osu.Database, good);
            Assert.That(Wait(TimeSpan.FromMinutes(1), counting), Is.EqualTo(!counting));
            Assert.That(game.Lazer.Status.Songs, Is.EqualTo(3));
        }

        [Test]
        public void WhileOsuSavesOnAndOnTheSongsAreCountedSeldom()
        {
            Begin(counting: true);
            for (int second = 0; second < 33; second++)
            {
                game.Osu.Save(game.Set(3 + second, "C" + second));
                Wait(LazerWatch.Every, numberShown: true);
            }

            Assert.That(game.Readings, Has.Count.EqualTo(3), "once in each ten seconds");
        }

        [Test]
        public void ASongWithAMissingChartCostsNoSecondReading()
        {
            MadeSet broken = game.Osu.Store(3, ("easy.osu", LazerTestLibrary.Chart("C", "Easy")), ("hard.osu", LazerTestLibrary.Chart("C", "Hard", 1200)));
            game.Osu.Save(broken);
            File.Delete(LazerLocation.FileOf(game.Osu.Folder, broken.Charts[0].Hash!));
            game.SwitchOn();
            Assert.That(game.Titles(), Is.EqualTo("A B C"));

            for (int change = 1; change <= 2; change++)
            {
                game.Osu.Save(game.Set(3 + change, "D" + change));
                Assert.That(Wait(AFewSeconds), Is.True);
                Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo(change == 1 ? "A B C D1" : "A B C D1 D2"));
                Assert.That(game.Readings, Has.Count.EqualTo(1 + change), "the scan takes what the watch has read");
            }

            game.Osu.Remove(3);
            Assert.That(Wait(AFewSeconds), Is.True);
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B D1 D2"));
        }

        [Test]
        public void TheWatchRunsByItselfAndEnds()
        {
            SwitchedOnAndRead();
            watch.Dispose();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            watch = new LazerWatch(game.Songs, game.Lazer, () => beingRead, () => clock.Elapsed);
            watch.Start();
            game.Osu.Save(game.Set(3, "C"));

            HangGuard.Until(watch.TakeScanDue, "the watch to notice the new set");
            watch.Dispose();
            Assert.That(game.Titles(onlyOsuLazer: true), Is.EqualTo("A B C"));
        }
    }
}
