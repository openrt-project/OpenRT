using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// Cached database startup, bounded root probing, two-pass background verification, object-preserving delta
    /// reconciliation, concurrent song+rating loads, and just-in-time verification before preview or gameplay.
    /// </summary>
    [TestFixture]
    public class CachedStartupAndTwoPassTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private static void TickUntil(LibraryGameRig rig, Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig.Tick();
            return condition();
        }, what);

        private static List<NotificationToast> Toasts(LibraryGameRig rig) =>
            (List<NotificationToast>)typeof(NotificationOverlay).GetField("activeToasts", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(rig.Get<NotificationOverlay>("notificationOverlay"))!;

        [Test]
        public void CachedListIsDeliveredFromDatabaseBeforeTouchingSongFoldersAndPreservesLikes()
        {
            folder.OneOfEveryKind();
            var initial = folder.Load(out _);
            using (var db = OpenRtDatabase.Open(folder.Root))
            {
                var music = new MusicStore(db);
                foreach (var set in initial) music.TrySetLiked(SongRef.Of(set), true, DateTime.UtcNow);
            }

            // Add a namesake archive so a premature everyFolderPresent=true on an incomplete set would move likes.
            using var releaseScan = new ManualResetEventSlim();
            using var cachedArrived = new ManualResetEventSlim();
            List<BeatmapSet>? cachedList = null;
            int subfolderListingsBeforeCache = 0;

            using var database = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(database))
            {
                ListSubfolders = dir =>
                {
                    if (!cachedArrived.IsSet) Interlocked.Increment(ref subfolderListingsBeforeCache);
                    releaseScan.Wait(HangGuard.Limit);
                    return dir.EnumerateDirectories();
                }
            };

            var deltas = new List<LibraryDelta>();
            var load = Task.Run(() => library.Load(
                progress: null,
                cached: sets =>
                {
                    cachedList = sets.ToList();
                    cachedArrived.Set();
                },
                delta: deltas.Add));

            HangGuard.Wait(cachedArrived, "the cached list from SQLite");
            Assert.That(subfolderListingsBeforeCache, Is.Zero, "cached list is delivered before walking song folders");
            Assert.That(cachedList!.Select(s => s.Meta.SongName),
                Is.EqualTo(new[] { "Mania", "Measures", "Packed", "Typed", "Unpacked", "Zipped" }));

            releaseScan.Set();
            HangGuard.Wait("the full two-pass scan", load);

            Assert.That(deltas, Is.Empty, "unchanged library emits zero deltas");
            var snapshot = cachedList!;
            Assert.That(load.Result, Has.Count.EqualTo(snapshot.Count));
            for (int i = 0; i < snapshot.Count; i++)
                Assert.That(load.Result[i], Is.SameAs(snapshot[i]), $"unchanged set {i} keeps exact object reference");
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM song_state WHERE liked_at_utc IS NOT NULL"), Is.EqualTo(6));
        }

        [Test]
        public void UnpluggedRootIsExcludedFromCachedListWithoutDeletingRowsRatingsOrLikes()
        {
            folder.OsuFolder("ext-song", "External Song");
            folder.Rtm("local-song", "Local Song");
            var initial = folder.Load(out _);
            var extSet = initial.Single(s => s.Meta.SongName == "External Song");

            using (var db = OpenRtDatabase.Open(folder.Root))
            {
                var music = new MusicStore(db);
                music.TrySetLiked(SongRef.Of(extSet), true, DateTime.UtcNow);
                var ratingStore = new RatingStore(db);
                using var ratingCache = new RatingCache(ratingStore, workers: 1, persist: true, rater: d => new ChartRatings
                {
                    ChartHash = d.ChartHash,
                    RatingHash = d.RatingHash,
                    At =
                    {
                        new RateRating { Rate = 0.75, Rr = 10.0, Sr = 10.0, RrStatus = RatingStatus.Rated },
                        new RateRating { Rate = 1.0, Rr = 12.0, Sr = 12.0, RrStatus = RatingStatus.Rated },
                        new RateRating { Rate = 1.5, Rr = 15.0, Sr = 15.0, RrStatus = RatingStatus.Rated }
                    }
                });
                ratingCache.Start(initial);
                HangGuard.Until(() => !ratingCache.Busy, "initial ratings to persist");
            }

            long ratingsBefore = folder.Query<long>("SELECT COUNT(*) FROM chart_ratings");
            Assert.That(ratingsBefore, Is.GreaterThan(0));

            // Unplug external folder before startup.
            string away = folder.External + "-unplugged";
            Directory.Move(folder.External, away);

            List<BeatmapSet>? cachedList = null;
            using (var db = OpenRtDatabase.Open(folder.Root))
            using (var library = new SongLibrary(folder.Root, new LibraryStore(db)))
            {
                var finalSets = library.Load(
                    progress: null,
                    cached: sets => cachedList = sets.ToList(),
                    delta: _ => { });

                Assert.That(cachedList, Is.Not.Null);
                Assert.That(cachedList!.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Local Song" }),
                    "songs from the unplugged root never appear in the initial cached list");
                Assert.That(finalSets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Local Song" }));
            }

            // DB rows, ratings, and likes for the unplugged root remain intact.
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets"), Is.EqualTo(2));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM map_sets WHERE state = 1"), Is.EqualTo(1));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM chart_ratings"), Is.EqualTo(ratingsBefore));
            Assert.That(folder.Query<long>("SELECT COUNT(*) FROM song_state WHERE liked_at_utc IS NOT NULL"), Is.EqualTo(1));
        }

        [Test]
        public void TimedOutRootProbeKeepsRememberedSongsInCachedListWithoutBlockingBeyondTimeout()
        {
            folder.OsuFolder("ext-song", "Slow Drive Song");
            folder.Rtm("local-song", "Local Song");
            folder.Load(out _);

            using var releaseSlowRoot = new ManualResetEventSlim();
            List<BeatmapSet>? cachedList = null;
            var watch = Stopwatch.StartNew();
            TimeSpan cachedElapsed = TimeSpan.Zero;

            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db))
            {
                RootProbeTimeout = TimeSpan.FromMilliseconds(120),
                RootProbe = root =>
                {
                    if (string.Equals(root, folder.External, StringComparison.Ordinal))
                    {
                        releaseSlowRoot.Wait(TimeSpan.FromSeconds(5));
                        return false;
                    }
                    return Directory.Exists(root);
                }
            };

            using var stop = new CancellationTokenSource();
            var load = Task.Run(() => library.Load(
                progress: null,
                cached: sets =>
                {
                    cachedElapsed = watch.Elapsed;
                    cachedList = sets.ToList();
                    stop.Cancel();
                },
                delta: null,
                cancel: stop.Token));

            HangGuard.Wait("cached startup with timed-out root", load);
            releaseSlowRoot.Set();

            Assert.That(cachedList, Is.Not.Null);
            Assert.That(cachedList!.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Local Song", "Slow Drive Song" }),
                "timed-out root keeps its remembered songs in the cached list");
            Assert.That(cachedElapsed, Is.LessThan(TimeSpan.FromSeconds(2)),
                "startup does not hang waiting for an unresponsive root");
        }

        [Test]
        public void Pass1CatchesAddedRemovedAndRenamedSongsAndPreservesUnchangedReferences()
        {
            folder.OsuFolder("keep-folder", "Keep Folder");
            string removeFolder = folder.OsuFolder("remove-folder", "Remove Folder");
            string renameFolder = folder.OsuFolder("rename-before", "Rename Folder");
            folder.Rtm("keep-archive", "Keep Archive");
            string removeArchive = folder.Rtm("remove-archive", "Remove Archive");
            folder.Load(out _);

            // Mutate disk before next launch: add a folder + archive, remove a folder + archive, rename a folder.
            folder.OsuFolder("added-folder", "Added Folder");
            folder.Rtm("added-archive", "Added Archive");
            Directory.Delete(removeFolder, recursive: true);
            File.Delete(removeArchive);
            Directory.Move(renameFolder, Path.Combine(folder.External, "rename-after"));

            List<BeatmapSet>? cachedList = null;
            List<BeatmapSet>? afterPass1 = null;
            LibraryPortions? portions = null;
            var pass1Deltas = new List<LibraryDelta>();
            bool pass1Done = false;

            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db))
            {
                Pass1Completed = () =>
                {
                    pass1Done = true;
                    afterPass1 = portions?.Sets.ToList();
                }
            };

            var finalSets = library.Load(
                progress: null,
                cached: sets =>
                {
                    cachedList = sets.ToList();
                    portions = new LibraryPortions(Array.Empty<BeatmapSet>());
                    portions.Reset(sets);
                },
                delta: d =>
                {
                    if (!pass1Done) pass1Deltas.Add(d);
                    portions?.Apply(d);
                });

            Assert.That(cachedList, Is.Not.Null);
            Assert.That(afterPass1, Is.Not.Null);
            var expectedTitles = new[] { "Added Archive", "Added Folder", "Keep Archive", "Keep Folder", "Rename Folder" };
            Assert.That(afterPass1!.Select(s => s.Meta.SongName), Is.EqualTo(expectedTitles),
                "Pass 1 catches added, removed, and renamed folders and archives before Pass 2 begins");
            Assert.That(finalSets.Select(s => s.Meta.SongName), Is.EqualTo(expectedTitles));
            Assert.That(pass1Deltas, Is.Not.Empty);

            // Unchanged songs keep exact BeatmapSet object references across cached -> Pass 1 -> final.
            var cachedKeepFolder = cachedList!.Single(s => s.Meta.SongName == "Keep Folder");
            var cachedKeepArchive = cachedList!.Single(s => s.Meta.SongName == "Keep Archive");
            Assert.That(afterPass1!.Single(s => s.Meta.SongName == "Keep Folder"), Is.SameAs(cachedKeepFolder));
            Assert.That(afterPass1!.Single(s => s.Meta.SongName == "Keep Archive"), Is.SameAs(cachedKeepArchive));
            Assert.That(finalSets.Single(s => s.Meta.SongName == "Keep Folder"), Is.SameAs(cachedKeepFolder));
            Assert.That(finalSets.Single(s => s.Meta.SongName == "Keep Archive"), Is.SameAs(cachedKeepArchive));
        }

        [Test]
        public void Pass2CatchesInPlaceFileEditWhenDirectoryWriteTimeIsPreservedAndWritesZeroForUnchangedSets()
        {
            string editedFolder = folder.OsuFolder("edited", "Before Edit", firstNote: 1000);
            folder.OsuFolder("untouched", "Untouched", firstNote: 1000);
            folder.Load(out _);

            // Simulate an in-place file edit that leaves the parent folder's own LastWriteTimeUtc unchanged.
            DateTime originalDirTime = Directory.GetLastWriteTimeUtc(editedFolder);
            string chartPath = Path.Combine(editedFolder, "Hard.osu");
            File.WriteAllText(chartPath, File.ReadAllText(chartPath).Replace("Title:Before Edit", "Title:After In-Place Edit"));
            Directory.SetLastWriteTimeUtc(editedFolder, originalDirTime);

            List<BeatmapSet>? cachedList = null;
            List<BeatmapSet>? afterPass1 = null;
            LibraryPortions? portions = null;
            var readPaths = new List<string>();
            bool pass1Done = false;
            var readDuringPass1 = new List<string>();
            var readDuringPass2 = new List<string>();

            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db))
            {
                Reading = path =>
                {
                    lock (readPaths)
                    {
                        readPaths.Add(path);
                        if (!pass1Done) readDuringPass1.Add(path);
                        else readDuringPass2.Add(path);
                    }
                },
                Pass1Completed = () =>
                {
                    pass1Done = true;
                    afterPass1 = portions?.Sets.ToList();
                }
            };

            var finalSets = library.Load(
                progress: null,
                cached: sets =>
                {
                    cachedList = sets.ToList();
                    portions = new LibraryPortions(Array.Empty<BeatmapSet>());
                    portions.Reset(sets);
                },
                delta: d => portions?.Apply(d));

            Assert.That(readDuringPass1, Is.Empty, "Pass 1 does not reread folders whose directory write time matches");
            Assert.That(afterPass1!.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Before Edit", "Untouched" }));
            Assert.That(readDuringPass2, Is.EqualTo(new[] { editedFolder }), "Pass 2 detects the in-place edit via file stamp");
            Assert.That(finalSets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "After In-Place Edit", "Untouched" }));

            var cachedUntouched = cachedList!.Single(s => s.Meta.SongName == "Untouched");
            Assert.That(finalSets.Single(s => s.Meta.SongName == "Untouched"), Is.SameAs(cachedUntouched),
                "unchanged set keeps exact object reference");
            Assert.That(finalSets.Single(s => s.Meta.SongName == "After In-Place Edit"),
                Is.Not.SameAs(cachedList!.Single(s => s.Meta.SongName == "Before Edit")));

            // A follow-up scan with no further changes performs zero DB writes and zero reads.
            using var watcher = db.CreateConnection();
            long DataVersion()
            {
                using var cmd = watcher.CreateCommand();
                cmd.CommandText = "PRAGMA data_version;";
                return (long)cmd.ExecuteScalar()!;
            }
            long before = DataVersion();
            readPaths.Clear();
            var settled = library.Load(progress: null, cached: _ => { }, delta: _ => { });
            Assert.That(readPaths, Is.Empty);
            Assert.That(DataVersion(), Is.EqualTo(before), "unchanged two-pass scan performs zero database writes");
            Assert.That(settled.Single(s => s.Meta.SongName == "Untouched"), Is.SameAs(cachedUntouched));
        }

        [Test]
        public void ConcurrentSongAndRatingDatabaseLoadSucceedsAndClosesCleanly()
        {
            folder.OneOfEveryKind();
            var initial = folder.Load(out _);
            using (var seedDb = OpenRtDatabase.Open(folder.Root))
            {
                var seedRatings = new RatingStore(seedDb);
                using var seedCache = new RatingCache(seedRatings, workers: 1, persist: true, rater: d => new ChartRatings
                {
                    ChartHash = d.ChartHash,
                    RatingHash = d.RatingHash,
                    At =
                    {
                        new RateRating { Rate = 0.75, Rr = 11.0, Sr = 5.0, RrStatus = RatingStatus.Rated },
                        new RateRating { Rate = 1.0, Rr = 14.0, Sr = 6.0, RrStatus = RatingStatus.Rated },
                        new RateRating { Rate = 1.5, Rr = 18.0, Sr = 7.5, RrStatus = RatingStatus.Rated }
                    }
                });
                seedCache.Start(initial);
                HangGuard.Until(() => !seedCache.Busy, "ratings to be persisted");
            }

            // Reopen database and load songs + ratings concurrently on separate SQLite read connections.
            using (var db = OpenRtDatabase.Open(folder.Root))
            {
                var ratingStore = new RatingStore(db);
                var libraryStore = new LibraryStore(db);
                int raterCalls = 0;
                using var ratingCache = new RatingCache(ratingStore, workers: 1, persist: false, rater: d =>
                {
                    Interlocked.Increment(ref raterCalls);
                    return new ChartRatings();
                }, loadAsync: true);
                using var library = new SongLibrary(folder.Root, libraryStore);

                var songTask = Task.Run(() => library.Load(progress: null, cached: _ => { }, delta: _ => { }));
                HangGuard.Wait("concurrent song load", songTask);
                HangGuard.Until(() => ratingCache.IsLoaded, "concurrent rating load");

                var loadedSets = songTask.Result;
                Assert.That(loadedSets, Has.Count.EqualTo(initial.Count));
                foreach (var diff in loadedSets.SelectMany(s => s.Difficulties))
                    Assert.That(ratingCache.TryGet(diff, out _), Is.True, $"cached rating loaded for {diff.Name}");

                // Starting RatingCache after library load should not re-rate or fail even with verifyFilesOnDisk=false.
                ratingCache.Start(loadedSets, verifyFilesOnDisk: false);
                HangGuard.Until(() => !ratingCache.Busy, "rating start with cached entries");
                Assert.That(raterCalls, Is.Zero);
            }

            // Dispose while async rating load is starting must complete cleanly before closing the database.
            using (var db = OpenRtDatabase.Open(folder.Root))
            {
                var ratingStore = new RatingStore(db);
                using var ratingCache = new RatingCache(ratingStore, workers: 1, persist: false, loadAsync: true);
                ratingCache.Dispose();
            }
        }

        [Test]
        public void JustInTimeVerificationDetectsUnchangedEditedAndVanishedSongsBeforePass2Completes()
        {
            string unchangedPath = folder.OsuFolder("unchanged", "Unchanged", firstNote: 1000);
            string editedPath = folder.OsuFolder("edited", "Original Title", firstNote: 1000);
            string vanishedPath = folder.OsuFolder("vanished", "Vanished", firstNote: 1000);
            folder.Load(out _);

            // Edit one folder in-place while preserving directory write time so Pass 1 does not catch it.
            DateTime editedDirTime = Directory.GetLastWriteTimeUtc(editedPath);
            string editedHard = Path.Combine(editedPath, "Hard.osu");
            File.WriteAllText(editedHard, File.ReadAllText(editedHard).Replace("Title:Original Title", "Title:JIT Updated Title"));
            Directory.SetLastWriteTimeUtc(editedPath, editedDirTime);

            using var beforePass2 = new ManualResetEventSlim();
            using var releasePass2 = new ManualResetEventSlim();
            List<BeatmapSet>? cachedList = null;

            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db))
            {
                Pass2Starting = () =>
                {
                    beforePass2.Set();
                    releasePass2.Wait(HangGuard.Limit);
                }
            };

            var load = Task.Run(() => library.Load(
                progress: null,
                cached: sets => cachedList = sets.ToList(),
                delta: _ => { }));

            HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2 begins");
            Assert.That(cachedList, Is.Not.Null);

            var cachedUnchanged = cachedList!.Single(s => s.FolderPath == unchangedPath);
            var cachedEdited = cachedList!.Single(s => s.FolderPath == editedPath);
            var cachedVanished = cachedList!.Single(s => s.FolderPath == vanishedPath);

            // Remove vanishedPath after Pass 1 saw it, before Pass 2 checks it.
            Directory.Delete(vanishedPath, recursive: true);

            Assert.That(library.NeedsVerification(cachedUnchanged), Is.True);
            Assert.That(library.NeedsVerification(cachedEdited), Is.True);
            Assert.That(library.NeedsVerification(cachedVanished), Is.True);

            var unchangedResult = library.VerifyNow(cachedUnchanged);
            Assert.That(unchangedResult.Status, Is.EqualTo(SongVerificationStatus.Current));
            Assert.That(library.NeedsVerification(cachedUnchanged), Is.False);

            var editedResult = library.VerifyNow(cachedEdited);
            Assert.That(editedResult.Status, Is.EqualTo(SongVerificationStatus.Changed));
            Assert.That(editedResult.Updated, Is.Not.Null);
            Assert.That(editedResult.Updated!.Meta.SongName, Is.EqualTo("JIT Updated Title"));
            Assert.That(library.NeedsVerification(cachedEdited), Is.False);

            var vanishedResult = library.VerifyNow(cachedVanished);
            Assert.That(vanishedResult.Status, Is.EqualTo(SongVerificationStatus.MissingOrUnreadable));
            Assert.That(library.NeedsVerification(cachedVanished), Is.False);

            releasePass2.Set();
            HangGuard.Wait("Pass 2 to complete", load);

            Assert.That(load.Result.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "JIT Updated Title", "Unchanged" }));
            Assert.That(load.Result.Single(s => s.FolderPath == unchangedPath), Is.SameAs(cachedUnchanged));
            Assert.That(load.Result.Single(s => s.FolderPath == editedPath), Is.SameAs(editedResult.Updated),
                "Pass 2 reuses the JIT-verified BeatmapSet reference without double-reading");
        }

        [Test]
        public void StartingAVanishedCachedSongBeforePass2ShowsUnreadableNoticeAndKeepsSongSelect()
        {
            string vanishedPath = folder.OsuFolder("vanished", "Vanished Song", firstNote: 1000);
            folder.OsuFolder("other", "Other Song", firstNote: 1000);
            folder.Load(out _);

            using var beforePass2 = new ManualResetEventSlim();
            using var releasePass2 = new ManualResetEventSlim();

            using var rig = new LibraryGameRig(folder.Root);
            rig.Get<SongLibrary>("songLibrary").Dispose();
            var library = new SongLibrary(folder.Root, rig.Store)
            {
                Pass2Starting = () =>
                {
                    beforePass2.Set();
                    releasePass2.Wait(HangGuard.Limit);
                }
            };
            rig.Set("songLibrary", library);

            rig.Call("DiscoverBeatmaps");
            HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2");
            TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 2, "cached songs on song select");

            var loaded = rig.Get<List<BeatmapSet>>("loadedBeatmaps");
            var vanishedSet = loaded.Single(s => s.FolderPath == vanishedPath);
            var otherSet = loaded.Single(s => s.FolderPath != vanishedPath);
            var list = rig.Get<ChartList>("chartList");
            list.Select(otherSet, otherSet.Difficulties[0]);

            // Delete the song on disk before Pass 2 reaches it, then attempt to start it.
            Directory.Delete(vanishedPath, recursive: true);
            rig.Game.StartGameplay(vanishedSet, vanishedSet.Difficulties[0]);

            TickUntil(rig, () => Toasts(rig).Any(t => t.Title == Texts.Messages.SongNoticeTitle()),
                "unreadable warning toast from JIT start verification");
            Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.SongSelect));

            releasePass2.Set();
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");

            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps").Select(s => s.Meta.SongName),
                Is.EqualTo(new[] { "Other Song" }));
            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps")[0], Is.SameAs(otherSet),
                "reconciliation keeps the existing BeatmapSet reference for the selected song");
            Assert.That(list.SelectedSet, Is.SameAs(otherSet));
        }

        [Test]
        public void StartingAnInPlaceEditedCachedSongBeforePass2StartsWithTheUpdatedChart()
        {
            string editedPath = folder.OsuFolder("edited", "Before Play Edit", firstNote: 1000);
            folder.Load(out _);

            DateTime originalDirTime = Directory.GetLastWriteTimeUtc(editedPath);
            string hardPath = Path.Combine(editedPath, "Hard.osu");
            File.WriteAllText(hardPath, File.ReadAllText(hardPath)
                .Replace("Title:Before Play Edit", "Title:After Play Edit")
                .Replace("OverallDifficulty:8", "OverallDifficulty:6"));
            Directory.SetLastWriteTimeUtc(editedPath, originalDirTime);

            using var beforePass2 = new ManualResetEventSlim();
            using var releasePass2 = new ManualResetEventSlim();

            using var rig = new LibraryGameRig(folder.Root);
            rig.Get<SongLibrary>("songLibrary").Dispose();
            var library = new SongLibrary(folder.Root, rig.Store)
            {
                Pass2Starting = () =>
                {
                    beforePass2.Set();
                    releasePass2.Wait(HangGuard.Limit);
                }
            };
            rig.Set("songLibrary", library);

            rig.Call("DiscoverBeatmaps");
            HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2");
            TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 1, "cached song on song select");

            var cachedSet = rig.Get<List<BeatmapSet>>("loadedBeatmaps")[0];
            var hardDiff = cachedSet.Difficulties.Single(d => d.Name == "Hard");
            Assert.That(hardDiff.OverallDifficulty, Is.EqualTo(8.0));

            rig.Game.StartGameplay(cachedSet, hardDiff);
            TickUntil(rig, () => rig.Get<ScreenState>("currentScreen") == ScreenState.Gameplay,
                "gameplay to begin with JIT-verified updated chart");

            var activeSet = rig.Get<BeatmapSet>("currentBeatmapSet");
            var activeDiff = rig.Get<BeatmapDifficulty>("currentDifficulty");
            Assert.That(activeSet.Meta.SongName, Is.EqualTo("After Play Edit"));
            Assert.That(activeDiff.OverallDifficulty, Is.EqualTo(6.0));

            rig.Game.ReturnToSongSelect();
            releasePass2.Set();
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");
        }

        [Test]
        public void CachedStartupThroughGameRigShowsCachedListBeforeScanCompletesAndKeepsLikesUnmoved()
        {
            folder.OsuFolder("b-liked", "Same Title");
            var initial = folder.Load(out _);
            using (var db = OpenRtDatabase.Open(folder.Root))
                new MusicStore(db).TrySetLiked(SongRef.Of(initial.Single()), true, DateTime.UtcNow);

            // Add a namesake archive and unplug the external folder so the cached list has only the archive
            // once discovered, while Pass 1/Pass 2 stay blocked before completion.
            folder.Rtm("a-namesake", "Same Title");
            folder.Load(out _);
            Directory.Move(folder.External, folder.External + "-unplugged");

            using var beforePass2 = new ManualResetEventSlim();
            using var releaseScan = new ManualResetEventSlim();

            using (var rig = new LibraryGameRig(folder.Root))
            {
                rig.Get<SongLibrary>("songLibrary").Dispose();
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store)
                {
                    Pass1Completed = () =>
                    {
                        beforePass2.Set();
                        releaseScan.Wait(HangGuard.Limit);
                    }
                });

                rig.Call("DiscoverBeatmaps");
                HangGuard.Wait(beforePass2, "Pass 1 to complete");
                TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 1,
                    "cached list excluding unplugged root");

                // Cached list was applied with final=false and everyFolderPresent=false, so likes did not move.
                Assert.That(rig.Get<bool>("libraryApplied"), Is.False);
                Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps")[0].SetKey, Is.EqualTo("a-namesake"));
                Assert.That(folder.Query<string>("SELECT group_concat(song_key) FROM song_state WHERE liked_at_utc IS NOT NULL"),
                    Is.EqualTo("b-liked"));

                releaseScan.Set();
                TickUntil(rig, () => rig.Get<bool>("libraryApplied"), "scan to finish");
            }

            Assert.That(folder.Query<string>("SELECT group_concat(song_key) FROM song_state WHERE liked_at_utc IS NOT NULL"),
                Is.EqualTo("b-liked"));
        }

        [Test]
        public void AsyncRatingLoadAdvancesProgressAndStartAvoidsDiskStatsForIdentifiedSets()
        {
            folder.Rtm("rated-archive", "Rated Archive");
            var initial = folder.Load(out _);
            var chart = initial.Single().Difficulties.Single();
            Assert.That(chart.ChartHash, Is.Not.Empty);

            using (var seedDb = OpenRtDatabase.Open(folder.Root))
            {
                using var seedCache = new RatingCache(new RatingStore(seedDb), workers: 1, persist: true, rater: d => new ChartRatings
                {
                    ChartHash = d.ChartHash,
                    RatingHash = d.RatingHash,
                    At =
                    {
                        new RateRating { Rate = 0.75, Rr = 9.0, Sr = 4.0, RrStatus = RatingStatus.Rated },
                        new RateRating { Rate = 1.0, Rr = 12.0, Sr = 5.0, RrStatus = RatingStatus.Rated },
                        new RateRating { Rate = 1.5, Rr = 16.0, Sr = 6.5, RrStatus = RatingStatus.Rated }
                    }
                });
                seedCache.Start(initial);
                HangGuard.Until(() => !seedCache.Busy, "seed rating to save");
            }

            using var db = OpenRtDatabase.Open(folder.Root);
            int raterCalls = 0;
            using var cache = new RatingCache(new RatingStore(db), workers: 1, persist: false, rater: _ =>
            {
                Interlocked.Increment(ref raterCalls);
                return new ChartRatings();
            }, loadAsync: true);

            HangGuard.Until(() => cache.IsLoaded, "async rating load to finish");
            Assert.That(cache.Progress, Is.GreaterThan(0), "async load advances Progress so song select refreshes ratings");
            Assert.That(cache.TryGet(chart, out var loaded), Is.True);
            Assert.That(loaded.RatingAt(1.0)!.Rr, Is.EqualTo(12.0).Within(0.01));

            // Even if the archive is gone from disk, Start with an identified non-failed cached rating does not touch disk.
            File.Delete(initial.Single().ArchivePath!);
            cache.Start(initial, verifyFilesOnDisk: false);
            HangGuard.Until(() => !cache.Busy, "rating start to finish");
            Assert.That(raterCalls, Is.Zero);
            Assert.That(cache.TryGet(chart, out _), Is.True);
        }
    }
}
