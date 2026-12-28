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

        /// <summary>
        /// A library ready to be shown: the sets with their mode tabs, and the rows of the list for the mode, search and
        /// order it was made for, all by <paramref name="Lists"/>. <paramref name="Final"/> is false for a portion of a scan
        /// that still runs. <paramref name="Order"/> is higher for what was read later. <paramref name="RatingChanges"/> is how
        /// often the shown ratings had changed when the rows were made.
        /// <paramref name="Dropped"/> is the set of the chart dropped onto the window as <paramref name="DropRequest"/>,
        /// when this library brings it.
        /// </summary>
        private sealed record PreparedLibrary(
            int Scan,
            long Order,
            List<BeatmapSet> Sets,
            bool Final,
            bool EveryFolderPresent,
            ModeLists Lists,
            SongSelectKeymodeTabs.Built Tabs,
            KeymodeKey? Keymode,
            string Query,
            SortMode Sort,
            int RatingChanges,
            List<ChartListItem> Rows,
            DroppedFile? DropRequest,
            BeatmapSet? Dropped)
        {
            /// <summary>Whether the reading ended in a fault, so that these are the songs that were there before.</summary>
            public bool Failed { get; init; }
        }

        /// <summary>How far the scan is, for the screens that say so. Replaced whole.</summary>
        private sealed record LibraryReading(LibraryProgress Progress, int? MinutesLeft, double StartedMs, bool Running);

        private PreparedLibrary? pendingLibrary;
        private volatile LibraryReading? libraryReading;
        private CancellationTokenSource? libraryStop;
        private int libraryScan;
        private long libraryOrder;
        // The order of the library on screen (update thread).
        private long shownOrder;

        /// <summary>
        /// Reads the chart library in the background, after stopping a scan that still runs. Songs reach the update thread
        /// in portions while the rest is read, and <see cref="ShowLibrary"/> takes each.
        /// </summary>
        private void DiscoverBeatmaps()
        {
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

            Task.Factory.StartNew(() =>
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    var sets = songLibrary.Load(Report, portions == null ? null : portion =>
                    {
                        if (portions.Add(portion) is { } shown) Hand(PrepareLibrary(scan, shown, final: false, everyFolderPresent: false));
                    }, stop.Token);
                    // A list cut short, by closing or by a newer scan, is not the library: taken for it, the songs not yet read
                    // would look renamed or gone.
                    if (stop.IsCancellationRequested || songLibrary.Stopped) return;
                    Console.WriteLine($"[INFO] chart library: {sets.Count} sets, {sets.Sum(s => s.Difficulties.Count)} difficulties in {watch.Elapsed.TotalSeconds:F1} s");
                    // Likes follow renamed songs only when the list holds every song there is.
                    Hand(PrepareLibrary(scan, sets, final: true, songLibrary.LastScanWhole && SongFoldersPresent()));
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

        // What a scan stopped for a newer one still makes is dropped, and so is what was read before a library that waits.
        private void Hand(PreparedLibrary library)
        {
            while (library.Scan == Volatile.Read(ref libraryScan))
            {
                var waiting = Volatile.Read(ref pendingLibrary);
                if (waiting != null && waiting.Scan == library.Scan && waiting.Order > library.Order) return;
                if (Interlocked.CompareExchange(ref pendingLibrary, library, waiting) == waiting) return;
            }
        }

        // The mode lists changed after this library was made ready: its tabs and rows are made anew, off the update thread.
        private void PrepareAgain(PreparedLibrary stale) => Task.Run(() =>
        {
            var lists = vsrgSettings.Lists;
            try
            {
                Hand(PrepareLibrary(stale.Scan, stale.Sets, stale.Final, stale.EveryFolderPresent) with { Order = stale.Order, Failed = stale.Failed });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WARN] ERR_MODE_LISTS_FAILED: {ex.Message}");
                // Shown as it was made, or the read would never end.
                failedModeLists = lists;
                Hand(stale);
            }
        });

        // Everything that takes time with a large library, so that applying it takes none.
        private PreparedLibrary PrepareLibrary(int scan, List<BeatmapSet> sets, bool final, bool everyFolderPresent)
        {
            long order = Interlocked.Increment(ref libraryOrder);
            // Read once: the tabs, the rows and the takeover go by the same lists.
            var lists = vsrgSettings.Lists;
            var tabs = SongSelectKeymodeTabs.Build(sets, lists);
            var before = Volatile.Read(ref loadedBeatmaps);
            // A chart dropped onto the window is selected as soon as it is there: by a portion only when the scan brought
            // it, and not the copy shown before.
            var request = dropSelection;
            var dropped = request == null ? null : FindDroppedSet(sets, request);
            if (dropped != null && !final && before.Contains(dropped)) dropped = null;
            // As the tabs choose when the library is applied: the tab in use once songs have been shown, else the first
            // with songs.
            var onScreen = keymodeTabSnapshot;
            KeymodeKey? wanted = onScreen.ActiveKeymode;
            if (dropped?.Difficulties.FirstOrDefault() is { } first) wanted = lists.PlayIn(first.Keymode, wanted);
            else if (!ReferenceEquals(lists, onScreen.Lists))
                wanted = HeirOf(wanted, highlighted?.Difficulty.Keymode, tabs, lists) ?? wanted;
            bool shownBefore = before.Count > 0;
            if (!tabs.Tabs.Any(tab => tab.Keymode == wanted && (shownBefore || tab.ChartCount > 0)))
                wanted = tabs.Tabs.Where(tab => tab.ChartCount > 0).Select(tab => (KeymodeKey?)tab.Keymode).FirstOrDefault() ?? wanted;
            // A chart dropped onto the window clears the search, so its rows are made without one.
            string query = dropped != null ? "" : searchQuery;
            var sort = searchSort;
            // Read before the rows are sorted, so that a rating which arrives meanwhile counts as after them.
            int ratingsSeen = Volatile.Read(ref ratingChanges);

            var rows = new List<ChartListItem>();
            if (wanted is KeymodeKey keymode)
            {
                var context = new SearchContext { DateAddedOf = dateAdded.Get, RatingOf = d => shownRatings.Of(d).SearchValue };
                foreach (var found in ChartSearch.Run(query, sort, sets, context, keymode, lists))
                {
                    foreach (var difficulty in found.Difficulties) rows.Add(new ChartListItem(found.Set, difficulty));
                }
            }
            return new PreparedLibrary(scan, order, sets, final, everyFolderPresent, lists, tabs, wanted, query, sort, ratingsSeen,
                rows, request, dropped);
        }

        /// <summary>Shows a whole library that was read elsewhere (update thread).</summary>
        private void ApplyLibrary(List<BeatmapSet> sets, bool everyFolderPresent) =>
            ShowLibrary(PrepareLibrary(Volatile.Read(ref libraryScan), sets, final: true, everyFolderPresent));

        /// <summary>
        /// Shows what a scan has made ready (update thread). Songs that are the same objects as before keep their place,
        /// their music and the scroll position; a song read anew is chosen again.
        /// </summary>
        private void ShowLibrary(PreparedLibrary library)
        {
            if (library.Scan != Volatile.Read(ref libraryScan) || library.Order < shownOrder) return;
            // Told other mode lists since it was made: its tabs and rows are not shown.
            var lists = vsrgSettings.Lists;
            if (!ReferenceEquals(library.Lists, lists) && !ReferenceEquals(lists, failedModeLists))
            {
                PrepareAgain(library);
                return;
            }
            shownOrder = library.Order;
            var sets = library.Sets;
            bool final = library.Final;
            bool firstLoad = final && !libraryApplied;

            // A chart dropped onto the window is selected, and shown even when the current search would hide it. Another
            // file dropped since this was prepared waits for a library prepared for it.
            var dropped = ReferenceEquals(dropSelection, library.DropRequest) ? library.Dropped : null;
            // A load that began before the copy landed does not list the chart; the reload that is due selects it.
            if (dropped != null || (final && !libraryReloadDue)) dropSelection = null;
            if (dropped != null) searchQuery = "";

            // Selecting a chart in the list switches to it (music, background, info); a reload keeps the current chart.
            var playing = ReadAgain(sets, currentBeatmapSet, currentDifficulty);
            var current = playing?.Difficulty;
            // The chart chosen a moment ago may not have loaded yet, so it is not always the one playing.
            var chosen = ReadAgain(sets, chartList.SelectedSet, chartList.SelectedDifficulty);
            bool kept = dropped == null
                && (currentBeatmapSet == null || ReferenceEquals(playing?.Set, currentBeatmapSet))
                && (chartList.SelectedSet == null || ReferenceEquals(chosen?.Set, chartList.SelectedSet));
            // Selecting the playing chart again reopens its track; a refresh resumes the music where it was.
            double? resumeAt = !kept && dropped == null && current != null ? currentTrack?.CurrentTime : null;
            // Reopening the track clears the pause, so it is read first.
            bool resumePaused = PausedByPlayer;
            // A search typed and not yet answered: the rows shown until now are not what it finds.
            bool searchUnanswered = searchMatches < 0;
            // Songs already shown move to other tabs when this library was made by other mode lists than theirs.
            bool listsChanged = loadedBeatmaps.Count > 0 && !ReferenceEquals(library.Lists, keymodeTabs.Lists);

            Volatile.Write(ref loadedBeatmaps, sets);
            if (final)
            {
                libraryLoading = false;
                libraryApplied = true;
                StartRating(sets);
                if (CanSavePlays) replayRepairScanner.Start();
                // Songs remembered by reference are gone when a library was read into new objects.
                if (!kept) shuffle.Clear();
                dateAdded.Clear();
            }

            var shownBefore = keymodeTabs.ActiveKeymode;
            KeymodeKey? tabWanted = null;
            if (dropped?.Difficulties.FirstOrDefault() is { } first) tabWanted = library.Lists.PlayIn(first.Keymode, shownBefore);
            else if (listsChanged) tabWanted = HeirOf(shownBefore, highlighted?.Difficulty.Keymode, library.Tabs, library.Lists);
            keymodeTabs.Lists = library.Lists;
            keymodeTabs.Rebuild(library.Tabs, tabWanted);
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
            if (listsChanged) songSelectScreen.CancelPointer();

            if (keymodeTabs.ActiveKeymode is KeymodeKey activeKm)
            {
                bool asPrepared = library.Keymode == activeKm && library.Query == searchQuery && library.Sort == searchSort;
                Interlocked.Increment(ref searchGeneration);
                if (asPrepared)
                {
                    searchDueMs = double.NaN;
                    // The rows of a search only now answered are new to the player.
                    chartList.PopulatePrepared(library.Rows, keepView: kept && !listsChanged && !searchUnanswered);
                    searchMatches = library.Rows.Count;
                    listedBySearch = true;
                }
                // Typed or changed while the rows were made, or ratings or mods changed since, whose re-sort ran on the rows
                // before these or is dropped with them: searched again, off this thread.
                if (!asPrepared || library.RatingChanges != ratingChanges) RefreshSearch();
                var preferred = dropped?.Difficulties.FirstOrDefault(d => library.Lists.Lists(activeKm, d.Keymode)) is { } added
                    ? new ChartListItem(dropped, added)
                    : chosen ?? playing;
                // Selected even when the list leaves it out, so that no search loses it to a reload. A search only now
                // answered chooses from what it lists, as it would have without the reload.
                if (!kept && preferred != null && library.Lists.Lists(activeKm, preferred.Difficulty.Keymode)
                    && (!searchUnanswered || chartList.Items.Count == 0 || chartList.Items.Any(i => ReferenceEquals(i.Difficulty, preferred.Difficulty))))
                    chartList.Select(preferred.Set, preferred.Difficulty);
                ForgetSelectionOfAnotherMode(activeKm);
            }
            else
            {
                chartList.PopulateBeatmaps(sets, dropped?.Difficulties[0] ?? current);
                listedBySearch = false;
            }
            if (resumeAt is double position && current != null && previewWanted is { } wanted && ReferenceEquals(wanted.Difficulty, current))
            {
                // The refreshed chart reopens its music without waiting for the selection delay, then seeks to where it was.
                previewResume = (current, position, resumePaused);
                previewDebounce.Cancel();
                previewWanted = null;
                int generation = Volatile.Read(ref previewGeneration);
                Task.Run(() => LoadPreview(generation, wanted.Set, wanted.Difficulty, keepsMusic: false, keepsMix: false));
            }
            else if (resumeAt is double switchedAt && currentDifficulty == current && currentTrack != null)
            {
                currentTrack.CurrentTime = switchedAt;
            }
            // Only once the list holds the new library: a frame drawn earlier would cache the old library's rows again.
            if (!kept) songSelectScreen.Reset();
            if (listsChanged)
            {
                FollowModeLists();
                // The music list of a first read is made once it is whole, and that of a whole library below.
                if (!final && libraryApplied) musicPlayer.LibraryLoaded(sets, everyFolderPresent: false);
            }
            if (!final) return;

            if (!keymodeTabs.HasMultipleTabs && (searchQuery.Length > 0 || searchSort != SortMode.Title)) SearchChanged(immediately: true);
            musicPlayer.LibraryLoaded(sets, library.EveryFolderPresent && UnlistedSongsAreGone);
            if (!library.Failed && (firstLoad || libraryRefreshRequested))
            {
                int difficulties = sets.Sum(s => s.Difficulties.Count);
                if (firstLoad) notificationOverlay.Post(Texts.Messages.LibraryTitle(), Texts.Messages.LibrarySize(sets.Count, difficulties));
                else notificationOverlay.Post(Texts.Messages.LibraryReloadedTitle(), Texts.Messages.LibrarySize(sets.Count, difficulties), ToastType.Success);
            }
            libraryRefreshRequested = false;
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
