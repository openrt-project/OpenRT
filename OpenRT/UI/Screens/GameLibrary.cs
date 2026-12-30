using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Library;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of reading the library. Reading, sorting, searching and building the list run on the library's own
    // thread; the update thread only takes what is ready, and shows how far the reading is.
    public partial class Game
    {
        // How long a scan runs before song select with songs says so: a short check of unchanged folders stays silent.
        private const double QuietScanMs = 500.0;
        private const int FolderNameRoom = 40;

        /// <summary>All that decides the tab and the rows of a library besides its songs: what the player looks at and has asked for.</summary>
        private sealed record LibraryQuestion(
            KeymodeKey? Tab, bool TabStays, KeymodeKey? Chosen, LaneLayouts Layouts, string Query, SortMode Sort, DroppedFile? DropRequest);

        // Any thread: what a worker reads while it changes no longer fits when the update thread compares.
        private LibraryQuestion QuestionNow() =>
            new(keymodeTabSnapshot.ActiveKeymode, keymodeTabs.Pinned, highlighted?.Difficulty.Keymode, vsrgSettings.Layouts,
                searchQuery, searchSort, dropSelection);

        /// <summary>
        /// A library ready to be shown: the sets with their mode tabs, the tab to show and its rows, all as
        /// <paramref name="Asked"/>. <paramref name="Layouts"/> are the choices the tab and the rows go by: those asked with, and
        /// what a dropped chart adds to them, by the layouts of <paramref name="NamedBy"/>. <paramref name="Final"/> is false
        /// for a portion of a scan that still runs. <paramref name="Order"/> is higher for what was read later.
        /// <paramref name="RatingChanges"/> is how often the shown ratings had changed when the rows were made.
        /// <paramref name="Dropped"/> is the set of the chart dropped onto the window, when this library brings it; the tab and
        /// the rows are then those of that chart, without a search.
        /// </summary>
        private sealed record PreparedLibrary(
            int Scan,
            long Order,
            List<BeatmapSet> Sets,
            bool Final,
            bool EveryFolderPresent,
            LibraryQuestion Asked,
            SongSelectKeymodeTabs.Built Tabs,
            KeymodeKey Tab,
            LaneLayouts Layouts,
            IReadOnlyList<KeymodeKey> NamedBy,
            int RatingChanges,
            List<ChartListItem> Rows,
            BeatmapSet? Dropped)
        {
            /// <summary>Whether the reading ended in a fault, so that these are the songs that were there before.</summary>
            public bool Failed { get; init; }

            /// <summary>The songs that are not among these and have not gone (<see cref="SongLibrary.HiddenSongs"/>).</summary>
            public IReadOnlySet<string>? Hidden { get; init; }

            /// <summary>Whether it is shown though the question has changed, because making it ready again failed.</summary>
            public bool ShownAsMade { get; init; }
        }

        /// <summary>How far the scan is, for the screens that say so. Replaced whole.</summary>
        private sealed record LibraryReading(LibraryProgress Progress, int? MinutesLeft, double StartedMs, bool Running);

        private PreparedLibrary? pendingLibrary;
        // While it runs, no other library is taken, so that a player who types on has one made ready at a time.
        private Task? preparingAgain;
        private volatile LibraryReading? libraryReading;
        private CancellationTokenSource? libraryStop;
        private Task? libraryTask;
        private int libraryScan;
        private long libraryOrder;
        // The order of the library on screen (update thread).
        private long shownOrder;

        /// <summary>
        /// Reads the chart library in the background, after stopping a scan that still runs. Songs reach the update thread
        /// in portions while the rest is read, and <see cref="ShowLibrary"/> takes each.
        /// </summary>
        private void DiscoverBeatmaps() => ReadLibrary(onlyOsuLazer: false);

        /// <param name="onlyOsuLazer">Whether only the songs of osu!lazer are looked at and the others stay as they are.</param>
        private void ReadLibrary(bool onlyOsuLazer)
        {
            osuLazerDue = false;
            libraryStop?.Cancel();
            var stop = libraryStop = new CancellationTokenSource();
            int scan = Interlocked.Increment(ref libraryScan);
            libraryLoading = true;
            // Visual snapshots wait for the whole library, so that no shot depends on how far the scan got.
            var portions = snapshotDirectory == null ? new LibraryPortions(loadedBeatmaps) : null;
            double startedMs = NowMs();
            var pace = new ReadingPace();
            var latest = LibraryProgress.Start;
            libraryReading = new LibraryReading(latest, null, startedMs, Running: true);

            void Report(LibraryProgress progress)
            {
                if (scan != Volatile.Read(ref libraryScan)) return;
                latest = progress;
                pace.Note(NowMs(), progress.Done);
                int? minutes = progress.Searching ? null : pace.MinutesLeft(progress.Found - progress.Done);
                libraryReading = new LibraryReading(progress, minutes, startedMs, Running: true);
            }

            libraryTask = Task.Factory.StartNew(() =>
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    Action<IReadOnlyList<BeatmapSet>>? onCached = portions == null ? null : cachedSets =>
                    {
                        if (stop.IsCancellationRequested || songLibrary.Stopped) return;
                        if (portions.Reset(cachedSets) is { } shown && !songLibrary.Paused)
                            Hand(PrepareLibrary(scan, shown, final: false, everyFolderPresent: false));
                    };
                    Action<LibraryDelta>? onDelta = portions == null ? null : d =>
                    {
                        if (stop.IsCancellationRequested || songLibrary.Stopped) return;
                        if (portions.Apply(d) is { } shown && !songLibrary.Paused)
                            Hand(PrepareLibrary(scan, shown, final: false, everyFolderPresent: false));
                    };
                    var sets = songLibrary.Load(Report, onCached, onDelta, stop.Token, onlyOsuLazer);
                    // A list cut short, by closing or by a newer scan, is not the library: taken for it, the songs not yet read
                    // would look renamed or gone.
                    if (stop.IsCancellationRequested || songLibrary.Stopped) return;
                    Console.WriteLine($"[INFO] chart library: {sets.Count} sets, {sets.Sum(s => s.Difficulties.Count)} difficulties in {watch.Elapsed.TotalSeconds:F1} s");
                    // Preparing the rows costs time too, so it waits for a play as well.
                    if (!songLibrary.WaitForTurn(stop.Token)) return;
                    // Before the rows are made, which can be in the order of these dates.
                    dateAdded.Clear();
                    // Likes follow renamed songs only when the list holds every song there is.
                    Hand(PrepareLibrary(scan, sets, final: true, songLibrary.LastScanWhole && SongFoldersPresent()) with { Hidden = songLibrary.HiddenSongs });
                    if (scan == Volatile.Read(ref libraryScan)) libraryReading = new LibraryReading(latest, null, startedMs, Running: false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Console.WriteLine($"[ERROR] ERR_LIBRARY_LOAD_FAILED: {ex.GetType().Name}: {ex.Message}");
                    // What is shown stays shown; a scan that failed says nothing about the songs.
                    Hand(PrepareLibrary(scan, SongsAfterAFault(portions), final: true, everyFolderPresent: false) with { Failed = true });
                    if (scan == Volatile.Read(ref libraryScan)) libraryReading = null;
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        // Not even the songs from before could be made ready (update thread). What is shown stays, and the player can read anew.
        private void EndFailedReading(Exception fault)
        {
            Console.WriteLine($"[ERROR] ERR_LIBRARY_PREPARE_FAILED: {fault.GetType().Name}: {fault.Message}");
            libraryTask = null;
            libraryReading = null;
            libraryLoading = false;
            libraryApplied = true;
            libraryRefreshRequested = false;
            musicPlayer.LibraryLoaded(loadedBeatmaps, everyFolderPresent: false);
        }

        // The songs shown when a scan failed, with those the scans before it listed among them.
        private List<BeatmapSet> SongsAfterAFault(LibraryPortions? portions)
        {
            portions ??= new LibraryPortions(Volatile.Read(ref loadedBeatmaps));
            try
            {
                portions.Add(songLibrary.Remembered());
            }
            // The database can be what failed, and the reading must still end.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_LOAD_FAILED: {ex.GetType().Name}: {ex.Message}");
            }
            return portions.Sets;
        }

        // What a scan stopped for a newer one still makes is dropped, and so is what was read before a library that waits. A
        // thread held up between the first look and the second cannot replace what a newer scan has left to be taken.
        private void Hand(PreparedLibrary library)
        {
            while (library.Scan == Volatile.Read(ref libraryScan))
            {
                var waiting = Volatile.Read(ref pendingLibrary);
                if (waiting != null && (waiting.Scan > library.Scan || (waiting.Scan == library.Scan && waiting.Order > library.Order))) return;
                if (Interlocked.CompareExchange(ref pendingLibrary, library, waiting) == waiting) return;
            }
        }

        // The player has asked for something else since this library was made ready: its tab and rows are made anew, off the
        // update thread, and the screen stays as it is until they are there.
        private void PrepareAgain(PreparedLibrary stale) => preparingAgain = Task.Run(() =>
        {
            try
            {
                Hand(PrepareLibrary(stale.Scan, stale.Sets, stale.Final, stale.EveryFolderPresent) with
                {
                    Order = stale.Order,
                    Failed = stale.Failed,
                    Hidden = stale.Hidden
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_PREPARE_FAILED: {ex.GetType().Name}: {ex.Message}");
                // Or the read would never end.
                Hand(stale with { ShownAsMade = true });
            }
        });

        // Everything that takes time with a large library, so that applying it takes none.
        private PreparedLibrary PrepareLibrary(int scan, List<BeatmapSet> sets, bool final, bool everyFolderPresent)
        {
            long order = Interlocked.Increment(ref libraryOrder);
            // Read once: the tab, the rows and the takeover go by the same question.
            var asked = QuestionNow();
            var tabs = SongSelectKeymodeTabs.Build(sets);
            // A chart dropped onto the window is selected as soon as it is there: by a portion only when the scan brought
            // it, and not the copy shown before.
            var dropped = asked.DropRequest == null ? null : FindDroppedSet(sets, asked.DropRequest);
            if (dropped != null && !final && Volatile.Read(ref loadedBeatmaps).Contains(dropped)) dropped = null;
            var wanted = dropped?.Difficulties.FirstOrDefault()?.Keymode ?? (asked.TabStays ? asked.Tab : null);
            var layouts = asked.Layouts;
            // The layout is the player's: a dropped chart of a kind it does not list is added to what it shows. The charts held
            // until now name the layout in use where there are any with those lanes, else the ones now arriving.
            IReadOnlyList<KeymodeKey> namedBy = tabs.Layouts;
            if (wanted is { Mode: GameMode.Vsrg, IsValid: true } made && dropped != null)
            {
                var held = LibraryLayouts();
                if (held.Any(made.IsInterchangeableWith)) namedBy = held;
                layouts = layouts.Opening(made, namedBy);
            }
            else if (dropped?.Difficulties.FirstOrDefault() is { Mode: GameMode.Typing } droppedTyping)
            {
                layouts = layouts.OpeningTyping(droppedTyping.TypingVariation);
            }
            var tab = TabFor(wanted, asked.Chosen, tabs, layouts);
            // Read before the rows are sorted, so that a rating which arrives meanwhile counts as after them.
            int ratingsSeen = Volatile.Read(ref ratingChanges);
            var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
            var found = ChartSearch.Run(dropped != null ? "" : asked.Query, asked.Sort, sets, context, tab, layouts);
            return new PreparedLibrary(scan, order, sets, final, everyFolderPresent, asked, tabs, tab, layouts, namedBy,
                ratingsSeen, RowsOf(found), dropped);
        }

        /// <summary>Shows a whole library that was read elsewhere (update thread).</summary>
        private void ApplyLibrary(List<BeatmapSet> sets, bool everyFolderPresent) =>
            ShowLibrary(PrepareLibrary(Volatile.Read(ref libraryScan), sets, final: true, everyFolderPresent));

        /// <summary>
        /// Shows what a scan has made ready (update thread): the songs, the tab, the rows and the chosen chart change together,
        /// or none of them while the library is made ready again for what the player has asked for since. Songs that are the
        /// same objects as before keep their place, their music and the scroll position; a song read anew is chosen again.
        /// </summary>
        private void ShowLibrary(PreparedLibrary library)
        {
            if (library.Scan != Volatile.Read(ref libraryScan) || library.Order < shownOrder) return;
            bool asAsked = library.Asked == QuestionNow();
            if (!asAsked && !library.ShownAsMade)
            {
                PrepareAgain(library);
                return;
            }
            shownOrder = library.Order;
            var sets = library.Sets;
            bool final = library.Final;
            bool firstLoad = final && !libraryApplied;

            // A chart dropped onto the window is selected, and shown even when the current search would hide it.
            var dropped = library.Dropped;
            // A load that began before the copy landed does not list the chart; the reload that is due selects it.
            if (dropped != null || (final && !libraryReloadDue)) dropSelection = null;
            if (dropped != null) searchQuery = "";

            // Selecting a chart in the list switches to it (music, background, info); a reload keeps the current chart.
            var playing = ReadAgain(sets, currentBeatmapSet, currentDifficulty)?.Set;
            string resumeSongId = BeatmapSet.SongIdOf(currentDifficulty);
            // The chart chosen a moment ago may not have loaded yet, so it is not always the one playing.
            bool kept = dropped == null
                && (currentBeatmapSet == null || sets.Contains(currentBeatmapSet))
                && (chartList.SelectedSet == null || sets.Contains(chartList.SelectedSet));
            // Selecting a song read anew reopens its track; the music resumes where it was. That of an unchanged song is
            // taken care of where its track is let go (ReleaseToReopen).
            double? resumeAt = dropped == null && playing != currentBeatmapSet ? currentTrack?.CurrentTime : null;
            // Reopening the track clears the pause, so it is read first.
            bool resumePaused = PausedByPlayer;

            Volatile.Write(ref loadedBeatmaps, sets);
            if (final)
            {
                libraryLoading = false;
                libraryApplied = true;
                StartRating(sets);
                if (CanSavePlays) replayRepairScanner.Start();
                // Songs remembered by reference are gone when a library was read into new objects.
                if (!kept) shuffle.Clear();
            }

            updateWatch?.Step("library tabs");
            var shownBefore = keymodeTabs.ActiveKeymode;
            if (dropped?.Difficulties.FirstOrDefault()?.Keymode is { Mode: GameMode.Vsrg, IsValid: true } made)
                vsrgSettings.ShowOpened(made, library.NamedBy);
            else if (dropped?.Difficulties.FirstOrDefault() is { Mode: GameMode.Typing } droppedTyping)
                vsrgSettings.ShowOpenedTyping(droppedTyping.TypingVariation);
            GoByLayouts(library.Layouts);
            // The rows are made by them.
            bool relisted = listDue;
            listDue = false;
            keymodeTabs.Rebuild(library.Tabs, library.Tab);
            PublishKeymodeTabSnapshot();
            modManager.ActiveMode = keymodeTabs.ActiveMode;
            if (!kept || shownBefore != keymodeTabs.ActiveKeymode)
            {
                rulesetMenuOpen = false;
                rulesetMenuHighlight = -1;
                leftScoringChoices.Clear();
                RefreshSongSelectRulesetSnapshot();
            }

            // Stops a glide, and drops a row held over from a list that is gone.
            if (relisted) songSelectScreen.CancelPointer();

            updateWatch?.Step("library rows");
            Interlocked.Increment(ref searchGeneration);
            if (asAsked) searchDueMs = double.NaN;
            ListCharts(library.Rows, dropped != null ? "" : library.Asked.Query, library.Asked.Sort, keepView: kept && !relisted,
                wanted: dropped?.Difficulties.FirstOrDefault(IsListedNow) is { } added ? new ChartListItem(dropped, added) : null);
            // Shown as it was made though the question has changed, or ratings or mods changed since the rows were made: their
            // re-sort ran on the rows before these or is dropped with them.
            if (!asAsked || library.RatingChanges != ratingChanges) RefreshSearch();
            if (resumeAt is double position && previewWanted is { } wanted && ReferenceEquals(wanted.Set, playing)
                && BeatmapSet.SongIdOf(wanted.Difficulty) == resumeSongId)
            {
                // The refreshed song reopens its music without waiting for the selection delay, then seeks to where it was.
                previewResume = (wanted.Set, resumeSongId, position, resumePaused);
                previewDebounce.Cancel();
                previewWanted = null;
                int generation = Volatile.Read(ref previewGeneration);
                Task.Run(() => LoadPreview(generation, wanted.Set, wanted.Difficulty, keepsMusic: false, keepsMix: false));
            }
            else if (resumeAt is double switchedAt && currentBeatmapSet == playing && BeatmapSet.SongIdOf(currentDifficulty) == resumeSongId && currentTrack != null)
            {
                currentTrack.CurrentTime = switchedAt;
            }
            if (final) RetryFailedLoads(kept);
            // Only once the list holds the new library: a frame drawn earlier would cache the old library's rows again.
            if (!kept) songSelectScreen.Reset();
            if (!final) return;

            updateWatch?.Step("library music list");
            musicPlayer.LibraryLoaded(sets, library.EveryFolderPresent && UnlistedSongsAreGone, library.Hidden);
            if (!library.Failed && (firstLoad || libraryRefreshRequested))
            {
                int difficulties = sets.Sum(s => s.Difficulties.Count);
                if (firstLoad) notificationOverlay.Post(Texts.Messages.LibraryTitle(), Texts.Messages.LibrarySize(sets.Count, difficulties));
                else notificationOverlay.Post(Texts.Messages.LibraryReloadedTitle(), Texts.Messages.LibrarySize(sets.Count, difficulties), ToastType.Success);
            }
            libraryRefreshRequested = false;
            TellOfUnreadSongFolders();
        }

        /// <summary>
        /// Tries again to load what could not be loaded, as while its drive was away (update thread). A song that did not
        /// change is the same object after a reading, so nothing else asks for its notes, music, sounds and picture once more.
        /// What did load is left alone.
        /// </summary>
        /// <param name="kept">Whether the current song is in the library as it was before.</param>
        private void RetryFailedLoads(bool kept)
        {
            songSelectScreen.Art.RetryFailed();
            chartSoundLoader?.RetryFailed();
            // The first mix is number 1, so this lets one that could not be opened be opened again.
            if (soundsTrack == null) soundsTrackVersion = 0;
            if (kept && !SelectionPending && !musicPlayer.IsListening && currentBeatmapSet is { } set && currentDifficulty is { } diff
                && (!diff.IsLoaded || (!diff.PlaysNoMusic && currentTrack is null or { ReadFailed: true })))
            {
                RequestPreview(set, diff);
            }
        }

        // The loading strip of an empty song select: the folder being read, how far it is, and the time left when known.
        private (string Title, string Detail, float Progress) ReadingStatus()
        {
            var reading = libraryReading;
            if (reading == null) return (Texts.SongSelect.LibraryLoading(), "", 0f);
            var progress = reading.Progress;
            string title = progress.Current.Length == 0
                ? Texts.SongSelect.LibraryLoading()
                : Texts.SongSelect.LibraryReadingFolder(Shortened(progress.Current));
            if (progress.Searching) return (title, progress.Found == 0 ? "" : Texts.SongSelect.LibraryFound(progress.Found), 0f);
            if (progress.Found == 0) return (title, "", 0f);
            string detail = reading.MinutesLeft is int minutes
                ? Texts.SongSelect.LibraryProgressLeft(progress.Done, progress.Found, minutes)
                : Texts.SongSelect.LibraryProgress(progress.Done, progress.Found);
            return (title, detail, (float)progress.Done / progress.Found);
        }

        // What song select with songs says in place of their count while the rest is read; null when there is nothing to say.
        private string? ReadingLine()
        {
            if (libraryReading is not { Running: true } reading || NowMs() - reading.StartedMs < QuietScanMs) return null;
            var progress = reading.Progress;
            if (progress.Searching) return Texts.SongSelect.LibraryReadingFound(progress.Found);
            return reading.MinutesLeft is int minutes
                ? Texts.SongSelect.LibraryReadingLeft(progress.Done, progress.Found, minutes)
                : Texts.SongSelect.LibraryReading(progress.Done, progress.Found);
        }

        // What the settings row of an added folder says instead of its path, or null for the path.
        private string? SongFolderNote(string folder)
        {
            if (libraryReading is not { } reading || !reading.Progress.Folders.TryGetValue(folder, out var progress)) return null;
            if (reading.Running)
            {
                if (progress.Searching) return Texts.Settings.SongFolderSearching(progress.Found);
                if (progress.Done < progress.Found) return Texts.Settings.SongFolderReading(progress.Done, progress.Found);
            }
            return progress.NotSearched > 0 ? Texts.Settings.SongFolderSkipped(progress.NotSearched, folder) : null;
        }

        private static string Shortened(string name) =>
            name.Length <= FolderNameRoom
                ? name
                : string.Concat(name.AsSpan(0, TextFit.CharacterStarts(name).Last(start => start < FolderNameRoom)), "\u2026");
    }
}
