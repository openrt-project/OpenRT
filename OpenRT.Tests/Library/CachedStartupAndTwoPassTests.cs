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
using OpenRT.UI.Preview;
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
            Assert.That(library.NeedsVerification(editedResult.Updated), Is.False);
            Assert.That(library.NeedsVerification(cachedEdited), Is.True,
                "stale cached reference still resolves as superseded until the UI switches to the updated set");
            var repeatedEdit = library.VerifyNow(cachedEdited);
            Assert.That(repeatedEdit.Status, Is.EqualTo(SongVerificationStatus.Changed));
            Assert.That(repeatedEdit.Updated, Is.SameAs(editedResult.Updated));

            var vanishedResult = library.VerifyNow(cachedVanished);
            Assert.That(vanishedResult.Status, Is.EqualTo(SongVerificationStatus.MissingOrUnreadable));
            Assert.That(library.NeedsVerification(cachedVanished), Is.True,
                "stale cached reference for a vanished song continues to report missing until the scan reconciles");
            Assert.That(library.VerifyNow(cachedVanished).Status, Is.EqualTo(SongVerificationStatus.MissingOrUnreadable));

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

        [Test]
        public void PreviewJitFollowedByStartOnInPlaceEditedCachedSongLaunchesUpdatedChart()
        {
            string editedPath = folder.OsuFolder("preview-edited", "Before Preview Edit", firstNote: 1000);
            folder.Load(out _);

            DateTime originalDirTime = Directory.GetLastWriteTimeUtc(editedPath);
            string hardPath = Path.Combine(editedPath, "Hard.osu");
            File.WriteAllText(hardPath, File.ReadAllText(hardPath)
                .Replace("Title:Before Preview Edit", "Title:After Preview Edit")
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
            var cachedHard = cachedSet.Difficulties.Single(d => d.Name == "Hard");
            Assert.That(cachedHard.OverallDifficulty, Is.EqualTo(8.0));

            // Select the cached set and let preview debounce fire so LoadPreview performs JIT verification first.
            var list = rig.Get<ChartList>("chartList");
            list.Select(cachedSet, cachedHard);
            TickUntil(rig,
                () => rig.Get<BeatmapSet?>("currentBeatmapSet")?.Meta.SongName == "After Preview Edit",
                "preview JIT verification to apply updated song");

            // Starting gameplay with the stale cachedSet still held by ChartList must launch the updated chart.
            rig.Game.StartGameplay(cachedSet, cachedHard);
            TickUntil(rig, () => rig.Get<ScreenState>("currentScreen") == ScreenState.Gameplay,
                "gameplay to begin after preview JIT verification");

            Assert.That(rig.Get<BeatmapSet>("currentBeatmapSet").Meta.SongName, Is.EqualTo("After Preview Edit"));
            Assert.That(rig.Get<BeatmapDifficulty>("currentDifficulty").OverallDifficulty, Is.EqualTo(6.0));

            rig.Game.ReturnToSongSelect();
            releasePass2.Set();
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");
        }

        [Test]
        public void VerifyNowBeforePass1ReachesEditedFolderDoesNotRevertKeptOrEmitStaleDelta()
        {
            string editedPath = folder.OsuFolder("early-jit", "Before Early JIT", firstNote: 1000);
            folder.Load(out _);

            DateTime originalDirTime = Directory.GetLastWriteTimeUtc(editedPath);
            string hardPath = Path.Combine(editedPath, "Hard.osu");
            File.WriteAllText(hardPath, File.ReadAllText(hardPath).Replace("Title:Before Early JIT", "Title:After Early JIT"));
            Directory.SetLastWriteTimeUtc(editedPath, originalDirTime);

            using var cachedArrived = new ManualResetEventSlim();
            using var releasePass1 = new ManualResetEventSlim();
            List<BeatmapSet>? cachedList = null;
            List<BeatmapSet>? afterPass1 = null;
            LibraryPortions? portions = null;
            var deltaTitles = new List<string>();
            int readCount = 0;

            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db))
            {
                Reading = path =>
                {
                    if (string.Equals(path, editedPath, StringComparison.Ordinal))
                        Interlocked.Increment(ref readCount);
                },
                ListSubfolders = dir =>
                {
                    releasePass1.Wait(HangGuard.Limit);
                    return dir.EnumerateDirectories();
                },
                Pass1Completed = () => afterPass1 = portions?.Sets.ToList()
            };

            var load = Task.Run(() => library.Load(
                progress: null,
                cached: sets =>
                {
                    cachedList = sets.ToList();
                    portions = new LibraryPortions(Array.Empty<BeatmapSet>());
                    portions.Reset(sets);
                    cachedArrived.Set();
                },
                delta: d =>
                {
                    foreach (var s in d.Changed) deltaTitles.Add(s.Meta.SongName);
                    foreach (var s in d.Added) deltaTitles.Add(s.Meta.SongName);
                    portions?.Apply(d);
                }));

            HangGuard.Wait(cachedArrived, "cached snapshot before Pass 1 walks folders");
            var cachedSet = cachedList!.Single(s => s.FolderPath == editedPath);

            // Run VerifyNow BEFORE Pass 1 enumerates the external folder.
            var jit = library.VerifyNow(cachedSet);
            Assert.That(jit.Status, Is.EqualTo(SongVerificationStatus.Changed));
            Assert.That(jit.Updated, Is.Not.Null);
            Assert.That(jit.Updated!.Meta.SongName, Is.EqualTo("After Early JIT"));

            releasePass1.Set();
            HangGuard.Wait("Pass 1 and Pass 2 to complete", load);

            Assert.That(readCount, Is.EqualTo(1), "edited folder is read once by VerifyNow and not reread by Pass 1 or Pass 2");
            Assert.That(deltaTitles, Does.Not.Contain("Before Early JIT"), "Pass 1 must not emit a stale delta reverting the JIT update");
            Assert.That(afterPass1!.Single().Meta.SongName, Is.EqualTo("After Early JIT"));
            Assert.That(afterPass1!.Single(), Is.SameAs(jit.Updated));
            Assert.That(load.Result.Single(), Is.SameAs(jit.Updated));

            // Follow-up scan must keep the exact JIT-verified object reference (proving kept[path] was not corrupted).
            var next = library.Load(progress: null, cached: _ => { }, delta: _ => { });
            Assert.That(next.Single(), Is.SameAs(jit.Updated));
        }

        [Test]
        public void OwningSourceIndexMatchesFolderFlagDirectRootAndCaseInsensitivePaths()
        {
            string sharedRoot = Path.Combine(folder.Root, "shared");
            string directRoot = Path.Combine(folder.Root, "direct-song");
            var sources = new SongSource[]
            {
                new ArchiveSource(sharedRoot),
                new ExternalSource(sharedRoot),
                new ExternalSource(directRoot)
            };

            Assert.That(SongLibrary.OwningSourceIndex(sources, Path.Combine(sharedRoot, "track.rtm"), isFolder: false), Is.EqualTo(0),
                "archive directly in shared root matches ArchiveSource");
            Assert.That(SongLibrary.OwningSourceIndex(sources, Path.Combine(sharedRoot, "MySong"), isFolder: true), Is.EqualTo(1),
                "folder inside shared root matches ExternalSource rather than ArchiveSource");
            Assert.That(SongLibrary.OwningSourceIndex(sources, directRoot, isFolder: true), Is.EqualTo(2),
                "song folder mounted directly at source.Root matches its ExternalSource");
            Assert.That(SongLibrary.OwningSourceIndex(sources, Path.Combine(sharedRoot, "track.rtm"), isFolder: true), Is.EqualTo(1),
                "isFolder flag selects folder source");

            var caseSources = new SongSource[]
            {
                new ArchiveSource(Path.Combine(folder.Root, "Maps")),
                new ExternalSource(Path.Combine(folder.Root, "Songs")),
                new ExternalSource(Path.Combine(folder.Root, "DirectTrack"))
            };
            Assert.That(
                SongLibrary.OwningSourceIndex(caseSources, Path.Combine(folder.Root, "maps", "demo.rtm"), isFolder: false, StringComparison.OrdinalIgnoreCase),
                Is.EqualTo(0));
            Assert.That(
                SongLibrary.OwningSourceIndex(caseSources, Path.Combine(folder.Root, "songs", "PackA"), isFolder: true, StringComparison.OrdinalIgnoreCase),
                Is.EqualTo(1));
            Assert.That(
                SongLibrary.OwningSourceIndex(caseSources, Path.Combine(folder.Root, "directtrack"), isFolder: true, StringComparison.OrdinalIgnoreCase),
                Is.EqualTo(2));

            // End-to-end cached startup with a song folder mounted directly as an external root includes it in cached sets.
            string directSongDir = folder.OsuFolder("mounted-direct", "Direct Root Song");
            File.WriteAllText(Path.Combine(folder.Root, ChartLibrary.SettingsFileName),
                "{ \"externalFolders\": [ " + System.Text.Json.JsonSerializer.Serialize(directSongDir) + " ] }");
            folder.Load(out _);

            List<BeatmapSet>? cached = null;
            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db));
            var finalSets = library.Load(progress: null, cached: sets => cached = sets.ToList(), delta: _ => { });
            Assert.That(cached, Is.Not.Null);
            Assert.That(cached!.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Direct Root Song" }));
            Assert.That(finalSets.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Direct Root Song" }));
        }

        [Test]
        public void StaleFolderWriteTicksSelfHealsAndSubsequentScanHitsPass1WithZeroWrites()
        {
            string songDir = folder.OsuFolder("legacy-ticks", "Legacy Ticks Song");
            folder.Load(out _);

            // Simulate a pre-existing database row with zeroed folder write_ticks.
            using (var db = OpenRtDatabase.Open(folder.Root))
            using (var conn = db.CreateConnection())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE map_sets SET write_ticks = 0 WHERE source_path = $path;";
                cmd.Parameters.AddWithValue("$path", songDir);
                cmd.ExecuteNonQuery();
            }

            long expectedTicks = Directory.GetLastWriteTimeUtc(songDir).Ticks;
            var readPaths = new List<string>();
            using var openDb = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(openDb))
            {
                Reading = path => { lock (readPaths) readPaths.Add(path); }
            };

            var first = library.Load(progress: null, cached: _ => { }, delta: _ => { });
            Assert.That(first.Select(s => s.Meta.SongName), Is.EqualTo(new[] { "Legacy Ticks Song" }));
            Assert.That(readPaths, Is.Empty, "healing stale write_ticks does not re-parse unchanged chart files");
            Assert.That(folder.Query<long>("SELECT write_ticks FROM map_sets WHERE source_path = '" + songDir.Replace("'", "''") + "'"),
                Is.EqualTo(expectedTicks), "stale folder write_ticks is healed in SQLite");

            using var watcher = openDb.CreateConnection();
            long DataVersion()
            {
                using var cmd = watcher.CreateCommand();
                cmd.CommandText = "PRAGMA data_version;";
                return (long)cmd.ExecuteScalar()!;
            }
            long before = DataVersion();
            var second = library.Load(progress: null, cached: _ => { }, delta: _ => { });
            Assert.That(readPaths, Is.Empty);
            Assert.That(DataVersion(), Is.EqualTo(before), "healed scan performs zero DB writes on subsequent startup");
            Assert.That(second[0], Is.SameAs(first[0]));
        }

        [Test]
        public void Pass2FlushesFinalDeltaImmediatelyEvenWithinPortionInterval()
        {
            string editedPath = folder.OsuFolder("pass2-flush", "Before Pass2 Flush", firstNote: 1000);
            folder.Load(out _);

            DateTime originalDirTime = Directory.GetLastWriteTimeUtc(editedPath);
            string hardPath = Path.Combine(editedPath, "Hard.osu");
            File.WriteAllText(hardPath, File.ReadAllText(hardPath).Replace("Title:Before Pass2 Flush", "Title:After Pass2 Flush"));
            Directory.SetLastWriteTimeUtc(editedPath, originalDirTime);

            bool pass1Done = false;
            var pass2ChangedTitles = new List<string>();
            using var db = OpenRtDatabase.Open(folder.Root);
            using var library = new SongLibrary(folder.Root, new LibraryStore(db))
            {
                Pass1Completed = () => pass1Done = true
            };

            var finalSets = library.Load(
                progress: null,
                cached: _ => { },
                delta: d =>
                {
                    if (pass1Done)
                    {
                        foreach (var set in d.Changed) pass2ChangedTitles.Add(set.Meta.SongName);
                    }
                });

            Assert.That(pass2ChangedTitles, Is.EqualTo(new[] { "After Pass2 Flush" }),
                "Pass 2 flushes its final delta even when it finishes within PortionEveryMs of Pass 1");
            Assert.That(finalSets.Single().Meta.SongName, Is.EqualTo("After Pass2 Flush"));
        }

        [Test]
        public void PausedScanPreservesPortionUpdatesWithoutHandingUntilResumed()
        {
            folder.OsuFolder("keep-song", "Keep Song");
            folder.Load(out _);
            folder.OsuFolder("new-song", "New Song");

            using var pausedDuringCached = new ManualResetEventSlim();
            using var pass1Done = new ManualResetEventSlim();
            using var releasePass2 = new ManualResetEventSlim();

            using var rig = new LibraryGameRig(folder.Root);
            rig.Get<SongLibrary>("songLibrary").Dispose();
            SongLibrary? library = null;
            int probed = 0;
            library = new SongLibrary(folder.Root, rig.Store)
            {
                RootProbe = root =>
                {
                    if (Interlocked.Exchange(ref probed, 1) == 0)
                    {
                        // Pause between ProbeRoots and onCached so onCached runs while Paused is true.
                        library!.Pause();
                        pausedDuringCached.Set();
                    }
                    return Directory.Exists(root);
                },
                Pass1Completed = () => pass1Done.Set(),
                Pass2Starting = () => releasePass2.Wait(HangGuard.Limit)
            };
            rig.Set("songLibrary", library);

            rig.Call("DiscoverBeatmaps");
            HangGuard.Wait(pausedDuringCached, "probe to pause before cached callback");
            rig.Tick();
            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps"), Is.Empty,
                "paused scan does not hand cached portions to the update thread while paused");

            // Resume: Pass 1 emits only the delta for New Song, which must merge onto Keep Song preserved in LibraryPortions.
            library.Resume();
            HangGuard.Wait(pass1Done, "Pass 1 to complete after resume");
            TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 2,
                "Pass 1 delta merged onto cached set preserved in LibraryPortions while paused");
            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps").Select(s => s.Meta.SongName),
                Is.EqualTo(new[] { "Keep Song", "New Song" }));

            releasePass2.Set();
            TickUntil(rig, () => rig.Get<bool>("libraryApplied"), "scan to finish after Pass 2");
        }

        [Test]
        public void ResultsPlayAndRetryAndOverlayCancellationHandlePendingStartCleanly()
        {
            string editedPath = folder.OsuFolder("results-play", "Before Results Play", firstNote: 1000);
            string vanishedPath = folder.OsuFolder("gameplay-retry-vanish", "Before Vanish Retry", firstNote: 1000);
            folder.Load(out _);

            DateTime editedDirTime = Directory.GetLastWriteTimeUtc(editedPath);
            string editedHard = Path.Combine(editedPath, "Hard.osu");
            File.WriteAllText(editedHard, File.ReadAllText(editedHard)
                .Replace("Title:Before Results Play", "Title:After Results Play")
                .Replace("OverallDifficulty:8", "OverallDifficulty:5"));
            Directory.SetLastWriteTimeUtc(editedPath, editedDirTime);

            // 1) Results PlayAction on an unverified edited cached song starts gameplay with the updated chart.
            using (var beforePass2 = new ManualResetEventSlim())
            using (var releasePass2 = new ManualResetEventSlim())
            using (var rig = new LibraryGameRig(folder.Root))
            {
                rig.Get<SongLibrary>("songLibrary").Dispose();
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store)
                {
                    Pass2Starting = () =>
                    {
                        beforePass2.Set();
                        releasePass2.Wait(HangGuard.Limit);
                    }
                });

                rig.Call("DiscoverBeatmaps");
                HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2");
                TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 2, "cached songs");

                var cachedEdited = rig.Get<List<BeatmapSet>>("loadedBeatmaps").Single(s => s.FolderPath == editedPath);
                var cachedDiff = cachedEdited.Difficulties.Single(d => d.Name == "Hard");
                rig.Set("currentScreen", ScreenState.Results);
                rig.Set("currentBeatmapSet", cachedEdited);
                rig.Set("currentDifficulty", cachedDiff);
                rig.Set("viewingSyntheticChart", false);

                rig.Call("PerformResultsAction", PlayResult.PlayAction);
                TickUntil(rig, () => rig.Get<ScreenState>("currentScreen") == ScreenState.Gameplay,
                    "Results Play action to launch updated chart");

                Assert.That(rig.Get<BeatmapSet>("currentBeatmapSet").Meta.SongName, Is.EqualTo("After Results Play"));
                Assert.That(rig.Get<BeatmapDifficulty>("currentDifficulty").OverallDifficulty, Is.EqualTo(5.0));

                rig.Game.ReturnToSongSelect();
                releasePass2.Set();
                TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");
            }

            // 2) Retry from Results on an unverified edited song raises the retry curtain (never sticks black) and launches updated chart.
            DateTime editedDirTime2 = Directory.GetLastWriteTimeUtc(editedPath);
            File.WriteAllText(editedHard, File.ReadAllText(editedHard)
                .Replace("Title:After Results Play", "Title:After Results Retry")
                .Replace("OverallDifficulty:5", "OverallDifficulty:4"));
            Directory.SetLastWriteTimeUtc(editedPath, editedDirTime2);

            using (var beforePass2 = new ManualResetEventSlim())
            using (var releasePass2 = new ManualResetEventSlim())
            using (var rig = new LibraryGameRig(folder.Root))
            {
                rig.Get<SongLibrary>("songLibrary").Dispose();
                rig.Set("songLibrary", new SongLibrary(folder.Root, rig.Store)
                {
                    Pass2Starting = () =>
                    {
                        beforePass2.Set();
                        releasePass2.Wait(HangGuard.Limit);
                    }
                });

                rig.Call("DiscoverBeatmaps");
                HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2");
                TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 2, "cached songs");

                var cachedEdited = rig.Get<List<BeatmapSet>>("loadedBeatmaps").Single(s => s.FolderPath == editedPath);
                var cachedDiff = cachedEdited.Difficulties.Single(d => d.Name == "Hard");
                long clock = 10_000L;
                rig.Set("frozenHoldClockMs", clock);
                rig.Set("currentScreen", ScreenState.Results);
                rig.Set("currentBeatmapSet", cachedEdited);
                rig.Set("currentDifficulty", cachedDiff);
                rig.Set("viewingSyntheticChart", false);

                rig.Call("RequestRetry", false);
                clock += RetryTransition.FallMs + 10;
                rig.Set("frozenHoldClockMs", clock);
                TickUntil(rig, () => rig.Get<ScreenState>("currentScreen") == ScreenState.Gameplay,
                    "Results retry to launch updated chart");

                Assert.That(rig.Get<BeatmapSet>("currentBeatmapSet").Meta.SongName, Is.EqualTo("After Results Retry"));
                Assert.That(rig.Get<BeatmapDifficulty>("currentDifficulty").OverallDifficulty, Is.EqualTo(4.0));
                var retry = rig.Get<RetryTransition>("retry");
                Assert.That(retry.Peek(clock).Phase, Is.EqualTo(RetryPhase.Black).Or.EqualTo(RetryPhase.Waiting),
                    "retry transition advanced past Falling so the curtain can rise");
                Assert.That(retry.Frame(clock).Phase, Is.EqualTo(RetryPhase.Black).Or.EqualTo(RetryPhase.Waiting));
                Assert.That(retry.Frame(clock + RetryTransition.BlackMs + RetryTransition.LongestRiseMs + 50).Phase,
                    Is.EqualTo(RetryPhase.None), "retry curtain clears completely instead of staying black");

                // 3) Retry from Gameplay on an unverified vanished song clears the retry curtain, returns to SongSelect, and posts a notice.
                var cachedVanished = rig.Get<List<BeatmapSet>>("loadedBeatmaps").Single(s => s.FolderPath == vanishedPath);
                Directory.Delete(vanishedPath, recursive: true);
                rig.Set("currentScreen", ScreenState.Gameplay);
                rig.Set("currentBeatmapSet", cachedVanished);
                rig.Set("currentDifficulty", cachedVanished.Difficulties[0]);

                clock += 1000;
                rig.Set("frozenHoldClockMs", clock);
                rig.Call("RequestRetry", false);
                clock += RetryTransition.FallMs + 10;
                rig.Set("frozenHoldClockMs", clock);
                TickUntil(rig, () => rig.Get<ScreenState>("currentScreen") == ScreenState.SongSelect,
                    "vanished Gameplay retry to return to SongSelect");

                Assert.That(retry.Peek(clock).Phase, Is.EqualTo(RetryPhase.None), "failed retry clears black curtain");
                Assert.That(Toasts(rig).Any(t => t.Title == Texts.Messages.SongNoticeTitle()), Is.True);

                releasePass2.Set();
                TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");
            }

            // 4) Opening an overlay cancels a pending SongSelect JIT start, and disposed SongLibrary bails out cleanly.
            DateTime editedDirTime3 = Directory.GetLastWriteTimeUtc(editedPath);
            File.WriteAllText(editedHard, File.ReadAllText(editedHard).Replace("Title:After Results Retry", "Title:Overlay Blocked Edit"));
            Directory.SetLastWriteTimeUtc(editedPath, editedDirTime3);

            using (var beforePass2 = new ManualResetEventSlim())
            using (var releasePass2 = new ManualResetEventSlim())
            using (var jitEntered = new ManualResetEventSlim())
            using (var releaseJit = new ManualResetEventSlim())
            using (var rig = new LibraryGameRig(folder.Root))
            {
                rig.Get<SongLibrary>("songLibrary").Dispose();
                var library = new SongLibrary(folder.Root, rig.Store)
                {
                    Reading = path =>
                    {
                        if (string.Equals(path, editedPath, StringComparison.Ordinal))
                        {
                            jitEntered.Set();
                            releaseJit.Wait(HangGuard.Limit);
                        }
                    },
                    Pass2Starting = () =>
                    {
                        beforePass2.Set();
                        releasePass2.Wait(HangGuard.Limit);
                    }
                };
                rig.Set("songLibrary", library);

                rig.Call("DiscoverBeatmaps");
                HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2");
                TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 1, "cached song");

                var cached = rig.Get<List<BeatmapSet>>("loadedBeatmaps")[0];
                rig.Game.StartGameplay(cached, cached.Difficulties[0]);
                HangGuard.Wait(jitEntered, "VerifyBeforeStart to enter JIT read");

                // Open Mods overlay while JIT start verification is in flight.
                rig.Call("OpenMods");
                releaseJit.Set();
                for (int i = 0; i < 10; i++) rig.Tick();

                Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.SongSelect),
                    "opening Mods cancels pending JIT gameplay start");
                Assert.That(rig.Get<ModSelectScreen>("modSelect").IsOpen, Is.True);

                // Calling StartGameplay after SongLibrary is disposed bails out cleanly without starting gameplay.
                releasePass2.Set();
                TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");
                rig.Get<ModSelectScreen>("modSelect").Close();
                library.Dispose();
                rig.Game.StartGameplay(cached, cached.Difficulties[0]);
                rig.Tick();
                Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.SongSelect));
            }
        }

        [Test]
        public void RatingCacheRateNowAndPrioritizeWaitForAsyncLoadAndDisposeWaitsForLoadCompletion()
        {
            // Seed 1 typing chart + 68 mania charts into RatingStore so Prioritize exceeds MaxUrgent (64).
            var typingSet = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Typed" }, SetKey = "typed-key" };
            var typingDiff = new BeatmapDifficulty
            {
                ParentSet = typingSet,
                Name = "Normal",
                Mode = GameMode.Typing,
                ChartHash = "typing-hash-0001",
                RatingHash = "typing-rating-0001",
                OverallDifficulty = 7.0
            };
            typingSet.Difficulties.Add(typingDiff);

            var allDiffs = new List<BeatmapDifficulty> { typingDiff };
            var sets = new List<BeatmapSet> { typingSet };
            for (int i = 0; i < 68; i++)
            {
                var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = $"Mania {i:D2}" }, SetKey = $"mania-{i:D2}" };
                var diff = new BeatmapDifficulty
                {
                    ParentSet = set,
                    Name = "4K",
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    ChartHash = $"mania-hash-{i:D4}",
                    RatingHash = $"mania-rating-{i:D4}",
                    OverallDifficulty = 8.0
                };
                set.Difficulties.Add(diff);
                sets.Add(set);
                allDiffs.Add(diff);
            }

            static ChartRatings MakeRatings(BeatmapDifficulty d, double rr) => new()
            {
                ChartHash = d.ChartHash,
                RatingHash = d.RatingHash,
                OverallDifficulty = d.OverallDifficulty,
                TempoBpm = 120.0,
                TimingHash = "timing",
                At =
                {
                    new RateRating { Rate = 0.75, Rr = rr - 2.0, Sr = 4.0, RrStatus = RatingStatus.Rated },
                    new RateRating { Rate = 1.0, Rr = rr, Sr = 5.0, RrStatus = RatingStatus.Rated },
                    new RateRating { Rate = 1.5, Rr = rr + 2.0, Sr = 6.0, RrStatus = RatingStatus.Rated }
                }
            };

            using (var seedDb = OpenRtDatabase.Open(folder.Root))
            {
                using var seedCache = new RatingCache(new RatingStore(seedDb), workers: 1, persist: true, rater: d => MakeRatings(d, 13.5));
                seedCache.Start(sets);
                HangGuard.Until(() => !seedCache.Busy, "seed 69 ratings into SQLite");
            }

            // Add an unrated 70th chart past MaxUrgent (64) to verify Prioritize does not drop it while async load runs.
            var unratedSet = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Unrated Tail" }, SetKey = "unrated-tail" };
            var unratedDiff = new BeatmapDifficulty
            {
                ParentSet = unratedSet,
                Name = "4K",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                ChartHash = "unrated-tail-hash",
                RatingHash = "unrated-tail-rating",
                OverallDifficulty = 8.0
            };
            unratedSet.Difficulties.Add(unratedDiff);
            allDiffs.Add(unratedDiff);

            using (var db = OpenRtDatabase.Open(folder.Root))
            {
                var ratedHashes = new List<string>();
                using var cache = new RatingCache(new RatingStore(db), workers: 1, persist: false, rater: d =>
                {
                    lock (ratedHashes) ratedHashes.Add(d.ChartHash);
                    return MakeRatings(d, 20.0);
                }, loadAsync: true);

                // RateNow waits for async load and returns the cached typing rating without re-rating or getting overwritten.
                var typedNow = cache.RateNow(typingDiff);
                Assert.That(typedNow.RatingAt(1.0)!.Rr, Is.EqualTo(13.5).Within(0.01));
                Assert.That(ratedHashes, Does.Not.Contain(typingDiff.ChartHash));

                // Prioritize waits for async load so the 69 already-rated charts do not exhaust MaxUrgent before unratedDiff.
                cache.Prioritize(allDiffs);
                HangGuard.Until(() => !cache.Busy && cache.TryGet(unratedDiff, out _), "unrated tail chart to be rated");
                Assert.That(ratedHashes, Is.EqualTo(new[] { unratedDiff.ChartHash }));
            }

            // Dispose waits until the background load task has fully completed (loadTask.IsCompleted == true).
            using (var db = OpenRtDatabase.Open(folder.Root))
            {
                var cache = new RatingCache(new RatingStore(db), workers: 1, persist: false, loadAsync: true);
                var loadTaskField = typeof(RatingCache).GetField("loadTask", BindingFlags.NonPublic | BindingFlags.Instance)!;
                cache.Dispose();
                var loadTask = (Task?)loadTaskField.GetValue(cache);
                Assert.That(loadTask, Is.Not.Null);
                Assert.That(loadTask!.IsCompleted, Is.True, "Dispose waits until LoadFromStoreAsync has exited completely");
            }
        }

        [Test]
        public void ResultsPendingFirstStartIsCanceledByOpenSettingsAndByRequestRetry()
        {
            string settingsPath = folder.OsuFolder("results-settings-cancel", "Results Settings Song", firstNote: 1000);
            string sidebarPath = folder.OsuFolder("results-sidebar-cancel", "Before Sidebar Edit", firstNote: 1000);
            string retryPath = folder.OsuFolder("results-retry-cancel", "Before Retry Cancel Edit", firstNote: 1000);
            folder.Load(out _);

            DateTime sidebarDirTime = Directory.GetLastWriteTimeUtc(sidebarPath);
            string sidebarHard = Path.Combine(sidebarPath, "Hard.osu");
            File.WriteAllText(sidebarHard, File.ReadAllText(sidebarHard).Replace("Title:Before Sidebar Edit", "Title:After Sidebar Edit"));
            Directory.SetLastWriteTimeUtc(sidebarPath, sidebarDirTime);

            DateTime retryDirTime = Directory.GetLastWriteTimeUtc(retryPath);
            string retryHard = Path.Combine(retryPath, "Hard.osu");
            File.WriteAllText(retryHard, File.ReadAllText(retryHard).Replace("Title:Before Retry Cancel Edit", "Title:After Retry Cancel Edit"));
            Directory.SetLastWriteTimeUtc(retryPath, retryDirTime);

            using var beforePass2 = new ManualResetEventSlim();
            using var releasePass2 = new ManualResetEventSlim();
            using var sidebarJitEntered = new ManualResetEventSlim();
            using var releaseSidebarJit = new ManualResetEventSlim();
            using var rig = new LibraryGameRig(folder.Root);
            rig.Get<SongLibrary>("songLibrary").Dispose();
            var library = new SongLibrary(folder.Root, rig.Store)
            {
                Reading = path =>
                {
                    if (string.Equals(path, sidebarPath, StringComparison.Ordinal))
                    {
                        sidebarJitEntered.Set();
                        releaseSidebarJit.Wait(HangGuard.Limit);
                    }
                },
                Pass2Starting = () =>
                {
                    beforePass2.Set();
                    releasePass2.Wait(HangGuard.Limit);
                }
            };
            rig.Set("songLibrary", library);

            rig.Call("DiscoverBeatmaps");
            try
            {
                HangGuard.Wait(beforePass2, "Pass 1 to finish before Pass 2");
                TickUntil(rig, () => rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == 3, "cached songs");

                var loaded = rig.Get<List<BeatmapSet>>("loadedBeatmaps");
                bool HasPendingStart()
                {
                    lock (rig.Get<object>("pendingStartLock"))
                        return rig.Get<object?>("pendingStartResult") != null;
                }

                // 1) OpenSettings cancels a queued PlayStart.First JIT verification on Results without launching gameplay.
                var settingsSet = loaded.Single(s => s.FolderPath == settingsPath);
                rig.Set("currentScreen", ScreenState.Results);
                rig.Set("currentBeatmapSet", settingsSet);
                rig.Set("currentDifficulty", settingsSet.Difficulties[0]);
                rig.Set("viewingSyntheticChart", false);
                rig.Call("PerformResultsAction", PlayResult.PlayAction);
                HangGuard.Until(HasPendingStart, "Results PlayStart.First verification to queue");

                rig.Call("OpenSettings");
                for (int i = 0; i < 10; i++) rig.Tick();
                Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.Results),
                    "OpenSettings cancels pending Results PlayStart.First instead of launching gameplay under Settings");
                Assert.That(rig.Get<bool>("settingsOpen"), Is.True);
                Assert.That(HasPendingStart(), Is.False);
                rig.Call("CloseSettings");

                // 2) OpenSettingsSidebar cancels an in-flight PlayStart.First JIT verification on Results.
                var sidebarSet = loaded.Single(s => s.FolderPath == sidebarPath);
                rig.Set("currentScreen", ScreenState.Results);
                rig.Set("currentBeatmapSet", sidebarSet);
                rig.Set("currentDifficulty", sidebarSet.Difficulties[0]);
                rig.Call("PerformResultsAction", PlayResult.PlayAction);
                HangGuard.Wait(sidebarJitEntered, "Results PlayStart.First JIT read to enter");

                rig.Call("OpenSettingsSidebar");
                releaseSidebarJit.Set();
                HangGuard.Until(() => library.TryResolveVerified(sidebarSet, out _), "in-flight JIT verification to finish");
                for (int i = 0; i < 10; i++) rig.Tick();
                Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.Results),
                    "OpenSettingsSidebar cancels in-flight Results PlayStart.First");
                Assert.That(rig.Get<bool>("settingsSidebarOpen"), Is.True);
                rig.Call("CloseSettingsSidebar");

                // 3) RequestRetry cancels an earlier PlayStart.First on Results so it cannot abort the retry fall.
                var retrySet = loaded.Single(s => s.FolderPath == retryPath);
                long clock = 20_000L;
                rig.Set("frozenHoldClockMs", clock);
                rig.Set("currentScreen", ScreenState.Results);
                rig.Set("currentBeatmapSet", retrySet);
                rig.Set("currentDifficulty", retrySet.Difficulties[0]);
                rig.Call("PerformResultsAction", PlayResult.PlayAction);
                HangGuard.Until(HasPendingStart, "Results PlayStart.First verification to queue before retry");

                rig.Call("RequestRetry", false);
                for (int i = 0; i < 10; i++) rig.Tick();
                var retry = rig.Get<RetryTransition>("retry");
                Assert.That(rig.Get<ScreenState>("currentScreen"), Is.EqualTo(ScreenState.Results),
                    "canceled PlayStart.First must not preempt an in-progress retry fall");
                Assert.That(rig.Get<bool>("retryPending"), Is.True);
                Assert.That(retry.Peek(clock).Phase, Is.EqualTo(RetryPhase.Falling));

                clock += RetryTransition.FallMs + 10;
                rig.Set("frozenHoldClockMs", clock);
                TickUntil(rig, () => rig.Get<ScreenState>("currentScreen") == ScreenState.Gameplay,
                    "retry fall to finish and launch gameplay");
                Assert.That(rig.Get<BeatmapSet>("currentBeatmapSet").Meta.SongName, Is.EqualTo("After Retry Cancel Edit"));
                Assert.That(retry.Frame(clock).Phase, Is.EqualTo(RetryPhase.Black).Or.EqualTo(RetryPhase.Waiting));
                Assert.That(retry.Frame(clock + RetryTransition.BlackMs + RetryTransition.LongestRiseMs + 50).Phase,
                    Is.EqualTo(RetryPhase.None));

                rig.Game.ReturnToSongSelect();
                releasePass2.Set();
                TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "Pass 2 to finish");
            }
            finally
            {
                releaseSidebarJit.Set();
                releasePass2.Set();
            }
        }
    }
}
