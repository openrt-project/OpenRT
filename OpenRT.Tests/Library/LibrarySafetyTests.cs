using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Storage;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// What a player did with a song survives a read that did not see every song, and one bad song never takes the others
    /// with it.
    /// </summary>
    [TestFixture]
    public class LibrarySafetyTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown()
        {
            try
            {
                folder.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // A scan the game left behind can still hold a file for a moment, and Windows deletes no open file.
                HangGuard.Until(() => TryDelete(folder.Root), "the game to let go of its files");
            }
        }

        private static bool TryDelete(string root)
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private void Like(BeatmapSet set)
        {
            using var database = OpenRtDatabase.Open(folder.Root);
            Assert.That(new MusicStore(database).TrySetLiked(SongRef.Of(set), true, DateTime.UtcNow), Is.True);
        }

        private string Liked() => folder.Query<string>("SELECT group_concat(song_key) FROM song_state WHERE liked_at_utc IS NOT NULL");

        private static void Read(LibraryGameRig rig)
        {
            rig.Call("DiscoverBeatmaps");
            HangGuard.Until(() =>
            {
                rig.Tick();
                return rig.Get<bool>("libraryApplied");
            }, "the library to be taken");
        }

        // A liked song, and a song of the same title and artist that the database does not know yet and that is read
        // before it. The liked one is changed, so that the next scan has to open it again.
        private string LikedSongWithANamesake(Func<string, int, string> write, string liked, string namesake)
        {
            string path = write(liked, 1000);
            Like(folder.Load(out _).Single());
            write(namesake, 1000);
            write(liked, 2000);
            return path;
        }

        private string Archive(string name, int firstNote) => folder.Rtm(name, "Same Title", firstNote);

        [Test]
        public void ClosingDuringAReadMovesNoLike()
        {
            LikedSongWithANamesake(Archive, "b-liked", "a-namesake");
            // Read before the liked song: the scan is held here, so that it stops before it reads that one.
            folder.Rtm("a-third", "Other");
            bool taken;
            using (var rig = new LibraryGameRig(folder.Root))
            {
                using var reached = new ManualResetEventSlim();
                SongLibrary library = null!;
                library = new SongLibrary(folder.Root, rig.Store)
                {
                    // One at a time, so that the liked song is not read beside the one the scan is held at.
                    Readers = 1,
                    Reading = path =>
                    {
                        if (Path.GetFileName(path) != "a-third.rtm") return;
                        reached.Set();
                        SpinWait.SpinUntil(() => library.Stopped, HangGuard.Limit);
                    }
                };
                rig.Set("songLibrary", library);
                rig.Call("DiscoverBeatmaps");
                HangGuard.Wait(reached, "the scan to reach the song before the liked one");

                // Closing stops the library first, and the update thread ticks on while the rest closes.
                library.Dispose();
                var ticking = Stopwatch.StartNew();
                while (ticking.ElapsedMilliseconds < 1000)
                {
                    rig.Tick();
                    Thread.Sleep(5);
                }

                taken = rig.Get<bool>("libraryApplied");
            }

            Assert.Multiple(() =>
            {
                Assert.That(taken, Is.False, "a list cut short is not taken for the library");
                Assert.That(Liked(), Is.EqualTo("b-liked"));
            });
        }

        private void StartTheGame()
        {
            using var rig = new LibraryGameRig(folder.Root);
            Read(rig);
        }

        [Test]
        public void ALikedSongThatCanNoLongerBeReadKeepsItsLikeReadAfterRead()
        {
            string liked = LikedSongWithANamesake(Archive, "b-liked", "a-namesake");
            File.WriteAllText(liked, "no longer a song");

            StartTheGame();
            Assert.That(Liked(), Is.EqualTo("b-liked"), "after the first read");

            StartTheGame();
            Assert.That(Liked(), Is.EqualTo("b-liked"), "after the read that knows it is unreadable");
        }

        [Test]
        public void AnUnreadableSongListedOnceKeepsItsKeyWhileItsFolderIsAway()
        {
            string song = folder.OsuFolder("b-liked", "Same Title");
            Like(folder.Load(out _).Single());
            folder.Rtm("a-namesake", "Same Title");
            foreach (string chart in Directory.GetFiles(song, "*.osu")) File.WriteAllText(chart, "no longer a chart");
            StartTheGame();

            string away = Path.Combine(folder.Root, "away");
            Directory.Move(folder.External, away);
            StartTheGame();
            Directory.Move(away, folder.External);
            StartTheGame();

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        [Test]
        public void ASongThatWasNeverReadableLeavesTheReadWhole()
        {
            File.WriteAllText(Path.Combine(folder.Beatmaps, "broken.rtm"), "not a song");
            folder.Rtm("good", "Good");
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database));

            library.Load();
            Assert.That(library.LastScanWhole, Is.True, "at its first read");

            library.Load();
            Assert.That(library.LastScanWhole, Is.True, "once it is remembered");
        }

        [Test]
        public void ALikedSongKeepsItsLikeWhileTheLinkedChartFolderIsAway()
        {
            string drive = Path.Combine(folder.Root, "drive");
            Directory.Move(folder.Beatmaps, drive);
            try
            {
                Directory.CreateSymbolicLink(folder.Beatmaps, drive);
            }
            catch (IOException ex)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                Assert.Ignore("This system does not let the test make a link: " + ex.Message);
            }
            folder.Rtm("b-liked", "Same Title");
            Like(folder.Load(out _).Single());
            folder.OsuFolder("a-namesake", "Same Title");

            Directory.Move(drive, drive + "-unplugged");
            StartTheGame();

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        [Test]
        public void ALikedSongKeepsItsLikeWhileTheListOfSongFoldersCannotBeRead()
        {
            folder.OsuFolder("b-liked", "Same Title");
            Like(folder.Load(out _).Single());
            folder.Rtm("a-namesake", "Same Title");
            File.WriteAllText(Path.Combine(folder.Root, ChartLibrary.SettingsFileName), "{ not a list of folders");

            StartTheGame();

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        // ---------------------------------------------------------------- a removed song folder

        private static void TickUntil(LibraryGameRig rig, Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig.Tick();
            return condition();
        }, what);

        private static List<string> Songs(LibraryGameRig rig) =>
            rig.Get<List<BeatmapSet>>("loadedBeatmaps").Select(set => set.SetKey).Order(StringComparer.Ordinal).ToList();

        private static bool Settled(LibraryGameRig rig) => !rig.Get<bool>("libraryReloadDue") && !rig.Get<bool>("libraryLoading");

        // The message that offers the undo stays while the pointer rests on it, however slow the machine is.
        private void RemoveTheFolder(LibraryGameRig rig)
        {
            rig.Call("RemoveExternalFolderByPath", folder.External);
            Toasts(rig).ActionPointerMoved(overCard: true, overButton: false);
        }

        private static NotificationOverlay Toasts(LibraryGameRig rig) => rig.Get<NotificationOverlay>("notificationOverlay");

        private void LikeASongOfTheFolderWithANamesake()
        {
            folder.OsuFolder("b-liked", "Same Title");
            Like(folder.Load(out _).Single());
            folder.Rtm("a-namesake", "Same Title");
        }

        [Test]
        public void ARemovalTakenBackAfterTheReloadKeepsTheLikes()
        {
            LikeASongOfTheFolderWithANamesake();
            using (var rig = new LibraryGameRig(folder.Root))
            {
                Read(rig);
                RemoveTheFolder(rig);
                TickUntil(rig, () => Settled(rig) && Songs(rig).Count == 1, "the library without the folder");

                Assert.That(Toasts(rig).InvokeAction(), Is.True);
                TickUntil(rig, () => Settled(rig) && Songs(rig).Count == 2, "the library with the folder again");
            }

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        [Test]
        public void ARemovalTakenBackDuringTheReloadKeepsTheLikes()
        {
            LikeASongOfTheFolderWithANamesake();
            using (var rig = new LibraryGameRig(folder.Root))
            {
                Read(rig);
                using var reached = new ManualResetEventSlim();
                using var goOn = new ManualResetEventSlim();
                rig.Get<SongLibrary>("songLibrary").Dispose();
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store)
                {
                    Reading = path =>
                    {
                        if (Path.GetFileName(path) != "c-new.rtm") return;
                        reached.Set();
                        goOn.Wait(HangGuard.Limit);
                    }
                });
                folder.Rtm("c-new", "Other");
                RemoveTheFolder(rig);
                rig.Tick();
                HangGuard.Wait(reached, "the reload that no longer lists the folder");

                Assert.That(Toasts(rig).InvokeAction(), Is.True);
                goOn.Set();
                TickUntil(rig, () => Settled(rig) && Songs(rig).Count == 3, "the library with the folder again");
            }

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        [Test]
        public void LikesFollowToTheOtherCopyOnceTheRemovalStands()
        {
            LikeASongOfTheFolderWithANamesake();
            using (var rig = new LibraryGameRig(folder.Root))
            {
                Read(rig);
                RemoveTheFolder(rig);
                TickUntil(rig, () => Settled(rig) && Songs(rig).Count == 1, "the library without the folder");

                Toasts(rig).DismissAction();
                rig.Call("RefreshLibrary");
                TickUntil(rig, () => Settled(rig), "the next reload");
            }

            Assert.That(Liked(), Is.EqualTo("a-namesake"));
        }

        [Test]
        public void LikesStayWhileTheFoldersOfADamagedListAreAddedAgain()
        {
            LikeASongOfTheFolderWithANamesake();
            File.WriteAllText(Path.Combine(folder.Root, ChartLibrary.SettingsFileName), "{ not a list of folders");
            string other = Directory.CreateDirectory(Path.Combine(folder.Root, "other-songs")).FullName;
            using (var rig = new LibraryGameRig(folder.Root))
            {
                Read(rig);
                ((SongFolderChanges)rig.Call("get_SongFolders")!).Add(other);
                Assert.That(rig.Get<bool>("libraryReloadDue"), Is.True, "the folder is added");
                TickUntil(rig, () => Settled(rig), "the library with the first folder");
                Assert.That(Songs(rig), Is.EqualTo(new[] { "a-namesake" }), "the folder of the liked song is still missing");
            }

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        [Test]
        public void ALikedSongAnotherProgramHoldsKeepsItsLike()
        {
            string liked = LikedSongWithANamesake(Archive, "b-liked", "a-namesake");

            using (new FileStream(liked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                using var rig = new LibraryGameRig(folder.Root);
                Read(rig);
                Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps").Select(s => s.SetKey), Is.EqualTo(new[] { "a-namesake" }));
            }

            Assert.That(Liked(), Is.EqualTo("b-liked"));
        }

        [Test]
        public void AFolderThatCannotBeListedKeepsItsSongsAndTheirLikes()
        {
            folder.OsuFolder(Path.Combine("sub", "b-liked"), "Same Title");
            Like(folder.Load(out _).Single());
            folder.OsuFolder("a-namesake", "Same Title");

            using (var rig = new LibraryGameRig(folder.Root))
            {
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store)
                {
                    ListSubfolders = listed => listed.Name == "sub"
                        ? throw new UnauthorizedAccessException("not allowed")
                        : listed.EnumerateDirectories()
                });
                Read(rig);
            }

            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state != 0"), Is.Zero, "no song is marked missing");
            Assert.That(Liked(), Is.EqualTo("sub/b-liked"));
        }

        [Test]
        public void AReaderThatFailsInAnUnexpectedWayCostsItsOwnSongOnly()
        {
            string bad = folder.Rtm("a-bad", "Bad");
            folder.Rtm("good", "Good");
            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ReadDone = path =>
                {
                    if (path == bad) throw new InvalidOperationException("a reader that did not expect this");
                }
            };

            var sets = library.Load();

            Assert.That(sets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Good" }));
        }

        private void RtmOf(string name, string meta, string difficulty)
        {
            using var zip = ZipFile.Open(Path.Combine(folder.Beatmaps, name + ".rtm"), ZipArchiveMode.Create);
            foreach (var (entry, text) in new[] { ("meta.json", meta), ("song-Hard.rtm.json", difficulty), ("audio.mp3", "a") })
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }

        private const string Notes = "{ \"name\": \"Hard\", \"notes\": [ null, { \"key\": \"a\", \"time\": 1000, \"type\": \"tap\" } ], "
            + "\"typingSections\": null }";

        [TestCase("\"timingPoints\": null, \"backgroundFiles\": null, \"difficulties\": null")]
        [TestCase("\"timingPoints\": [ null ], \"backgroundFiles\": [ null ], \"difficulties\": [ null ], \"songName\": null")]
        public void ARhythmTyperSongWithNullsIsReadLikeOneThatLeavesThemOut(string nulls)
        {
            RtmOf("nulls", "{ \"artistName\": \"Artist\", " + nulls + " }", Notes);
            folder.Rtm("other", "Other");

            var sets = folder.Load(out _);

            Assert.That(sets.Select(s => s.SetKey), Is.EquivalentTo(new[] { "nulls", "other" }));
            var read = sets.Single(s => s.SetKey == "nulls").Difficulties.Single();
            Assert.That(read.NoteCount, Is.EqualTo(1));
            Assert.That(RtmParser.LoadDifficulty(read), Is.True);
        }
    }
}
