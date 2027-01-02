using System;
using System.Collections.Generic;
using System.Threading;
using OpenRT.Beatmaps;

namespace OpenRT
{
    public partial class Game
    {
        // The fast-scroll performance snapshot moves the selection like a held arrow key (about 33 rows a second) and
        // records the interval of every frame drawn meanwhile, so a stall on either thread shows up as a long frame.
        private const int FastScrollRows = 300;
        // The row the run starts from; a library with fewer rows starts at its last one.
        private const int FastScrollStartRow = 200;
        private const double FastScrollRowMs = 30.0;
        private const double FastScrollWarmUpMs = 2000.0;
        private readonly object frameProbeSync = new();
        private List<double>? frameProbe;
        private int fastScrollRowsLeft;
        private double fastScrollNextRowMs;
        // A performance run (fast scroll, search) measures what a frame costs, so it draws without vsync or the draw thread's rate
        // cap. The update thread asks for it; the draw thread applies it, because the swapchain belongs to the thread that presents.
        private volatile bool perfRunUncapped;

        // The search performance snapshot applies these queries through the real search path, a pause apart, and records the
        // longest frame drawn after each: a search replaces every visible row at once.
        private static readonly string[] SearchRunQueries = { "a", "ka", "kar", "kare", "", "the", "zz", "" };
        private const double SearchRunQueryMs = 400.0;
        // How long after the pause following the last query the run waits for that query's list before it ends anyway.
        private const double SearchRunResultWaitMs = 600.0;
        private BeatmapSet? searchRunSavedSet;
        private BeatmapDifficulty? searchRunSavedDifficulty;
        private int searchRunNext = -1;
        private double searchRunNextMs;
        private readonly List<int> searchRunFrameMarks = new();
        private TimeSpan perfRunGcPause;
        private int perfRunFullCollections;

        // The gameplay performance snapshot autoplays the densest loaded chart without a frame cap and records every frame drawn in
        // a window that opens at the first note, with the text rasterised in it: the score, the combo and the pressed keys change
        // most often on a dense chart, and no text may be rasterised inside a frame of play.
        private const double DenseRunWindowMs = 8000.0;
        // The untimed pass before the measured one (see BuildPerfRunSteps) plays this long from the first note.
        private const double DenseRunWarmUpWindowMs = 3000.0;
        // True while a perf run's untimed warm-up pass runs: the same scroll, the same queries, or the first DenseRunWarmUpWindowMs of the dense chart, with nothing recorded.
        private bool perfWarmingUp;
        // A chart's notes must outlast the window, or the results screen would end the run.
        private const double DenseRunMinSpanMs = DenseRunWindowMs + 500.0;
        private const double DenseRunStallMs = 33.0;
        private const double DenseRunStartGraceMs = 10000.0;
        private BeatmapDifficulty? denseRunDifficulty;
        private string denseRunName = "";
        private double denseRunNotesPerSecond;
        private double denseRunFirstNoteMs;
        private double denseRunGiveUpMs;
        private double denseRunWindowStartMs = double.NaN;
        private long denseRunRasterisations;

        /// <summary>
        /// Starts the fast-scroll run: art loads as in play (in the background, within a frame budget) instead of inside the
        /// frame as the other snapshots do, so the run measures what a player sees.
        /// </summary>
        private void StartFastScroll()
        {
            if (chartList.Items.Count == 0) return;
            var start = chartList.Items[Math.Min(FastScrollStartRow, chartList.Items.Count - 1)];
            chartList.Select(start.Set, start.Difficulty);
            songSelectScreen.SynchronousArt = false;
            perfRunUncapped = true;
            fastScrollRowsLeft = FastScrollRows;
            // The step before this one switched the interface mode, and the first frames after a switch lay the whole screen
            // out again; the run starts after they have passed, so it measures scrolling.
            fastScrollNextRowMs = NowMs() + FastScrollWarmUpMs;
        }

        /// <summary>
        /// Starts the search run: art and text load as in play, and the queries are applied one after another through the search
        /// path a typing player uses, starting after the warm-up the fast-scroll run also waits out.
        /// </summary>
        private void StartSearchRun()
        {
            if (chartList.Items.Count == 0) return;
            // The searches replace the list and its selection; the steps after this one expect the song they had.
            searchRunSavedSet = chartList.SelectedSet;
            searchRunSavedDifficulty = chartList.SelectedDifficulty;
            songSelectScreen.SynchronousArt = false;
            perfRunUncapped = true;
            searchRunNext = 0;
            searchRunNextMs = NowMs() + FastScrollWarmUpMs;
        }

        /// <summary>
        /// Applies the next query of the search run when it is due; after the last one it waits out one more pause, then logs the
        /// frame statistics of the run and the longest frame after each query. Returns whether a run is active.
        /// </summary>
        private bool AdvanceSearchRun(double nowMs)
        {
            if (searchRunNext < 0) return false;
            if (nowMs < searchRunNextMs) return true;

            if (searchRunNext == 0)
            {
                lock (frameProbeSync)
                {
                    frameProbe = new List<double>(SearchRunQueries.Length * 400);
                    searchRunFrameMarks.Clear();
                }
                perfRunGcPause = GC.GetTotalPauseDuration();
                perfRunFullCollections = GC.CollectionCount(2);
            }

            if (searchRunNext < SearchRunQueries.Length)
            {
                lock (frameProbeSync) searchRunFrameMarks.Add(frameProbe?.Count ?? 0);
                searchQuery = SearchRunQueries[searchRunNext++];
                SearchChanged(immediately: true);
                searchRunNextMs = nowMs + SearchRunQueryMs;
                return true;
            }

            // The last query's list is applied by the update thread a little after the search ran; the run ends once it is in, or after a wait.
            if (searchMatches < 0 && nowMs < searchRunNextMs + SearchRunResultWaitMs) return true;

            List<double> frames;
            List<int> marks;
            lock (frameProbeSync)
            {
                frames = frameProbe ?? new List<double>();
                frameProbe = null;
                marks = new List<int>(searchRunFrameMarks);
            }
            searchRunNext = -1;
            songSelectScreen.SynchronousArt = true;
            perfRunUncapped = false;
            if (searchRunSavedSet != null && searchRunSavedDifficulty != null) chartList.Select(searchRunSavedSet, searchRunSavedDifficulty);
            searchRunSavedSet = null;
            searchRunSavedDifficulty = null;
            if (perfWarmingUp)
            {
                snapshotStepStart = nowMs;
                return false;
            }

            VisualSnapshotReporting.RecordSearchRun(perfRunResults, frames, marks, SearchRunQueries, SearchRunQueryMs, perfRunGcPause, perfRunFullCollections);
            snapshotStepStart = nowMs;
            return false;
        }

        /// <summary>Moves the selection one row per <see cref="FastScrollRowMs"/> while a fast-scroll run is active, then logs its frame statistics.</summary>
        private bool AdvanceFastScroll(double nowMs)
        {
            if (fastScrollRowsLeft <= 0) return false;
            if (nowMs < fastScrollNextRowMs) return true;

            if (fastScrollRowsLeft == FastScrollRows)
            {
                lock (frameProbeSync) frameProbe = new List<double>(FastScrollRows * 4);
                perfRunGcPause = GC.GetTotalPauseDuration();
                perfRunFullCollections = GC.CollectionCount(2);
            }

            // A row that took longer than its slot delays the next one instead of queueing a burst behind it.
            chartList.SelectNext();
            fastScrollNextRowMs = nowMs + FastScrollRowMs;
            if (--fastScrollRowsLeft > 0) return true;

            List<double> frames;
            lock (frameProbeSync)
            {
                frames = frameProbe ?? new List<double>();
                frameProbe = null;
            }
            songSelectScreen.SynchronousArt = true;
            perfRunUncapped = false;
            if (perfWarmingUp)
            {
                snapshotStepStart = nowMs;
                return false;
            }
            VisualSnapshotReporting.RecordFastScrollRun(perfRunResults, frames, FastScrollRows, FastScrollRowMs, perfRunGcPause, perfRunFullCollections);
            // The step's wait counts from here, so the shot is taken after the art has settled.
            snapshotStepStart = nowMs;
            return false;
        }

        /// <summary>
        /// Starts the densest chart of the library (most notes per second between its first and last note, among charts that last
        /// longer than the window) on autoplay and lifts the frame cap; <see cref="AdvanceDenseRun"/> measures it.
        /// </summary>
        private void StartDenseRun()
        {
            if (VisualSnapshotFixtures.FindDenseChart(loadedBeatmaps, DenseRunMinSpanMs) is not { } dense) return;

            CloseSettings();
            if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
            StartGameplay(dense.Set, dense.Difficulty);
            denseRunName = $"{dense.Set.Meta.SongName} [{dense.Difficulty.Name}]";
            denseRunNotesPerSecond = dense.NotesPerSecond;
            denseRunFirstNoteMs = dense.FirstNoteMs;
            denseRunGiveUpMs = NowMs() + skinManager.InitialDelayMs.Value + dense.FirstNoteMs + DenseRunStartGraceMs;
            denseRunWindowStartMs = double.NaN;
            denseRunDifficulty = dense.Difficulty;
            perfRunUncapped = true;
        }

        /// <summary>
        /// Opens the window at the first note, closes it <see cref="DenseRunWindowMs"/> later and logs the frame statistics and the
        /// text rasterised meanwhile. Returns whether a run is active.
        /// </summary>
        private bool AdvanceDenseRun(double nowMs)
        {
            if (denseRunDifficulty == null) return false;

            if (double.IsNaN(denseRunWindowStartMs))
            {
                if (Volatile.Read(ref gameplayTimeMs) >= denseRunFirstNoteMs)
                {
                    lock (frameProbeSync) frameProbe = new List<double>(8192);
                    perfRunGcPause = GC.GetTotalPauseDuration();
                    perfRunFullCollections = GC.CollectionCount(2);
                    denseRunRasterisations = renderer.FontAtlas.Rasterisations;
                    denseRunWindowStartMs = nowMs;
                    return true;
                }
                if (nowMs < denseRunGiveUpMs && currentScreen == ScreenState.Gameplay) return true;

                Console.WriteLine("[WARN] ERR_SNAPSHOT_DENSE_RUN_NOT_STARTED: the first note was not reached");
                denseRunDifficulty = null;
                perfRunUncapped = false;
                snapshotStepStart = nowMs;
                return false;
            }

            double windowMs = perfWarmingUp ? DenseRunWarmUpWindowMs : DenseRunWindowMs;
            if (nowMs - denseRunWindowStartMs < windowMs && currentScreen == ScreenState.Gameplay) return true;

            List<double> frames;
            lock (frameProbeSync)
            {
                frames = frameProbe ?? new List<double>();
                frameProbe = null;
            }
            long rasterised = renderer.FontAtlas.Rasterisations - denseRunRasterisations;
            double windowS = (nowMs - denseRunWindowStartMs) / 1000.0;
            denseRunDifficulty = null;
            perfRunUncapped = false;
            if (perfWarmingUp)
            {
                snapshotStepStart = nowMs;
                return false;
            }

            VisualSnapshotReporting.RecordDenseRun(perfRunResults, frames, rasterised, windowS, DenseRunStallMs, denseRunName, denseRunNotesPerSecond, perfRunGcPause, perfRunFullCollections);
            // The step's wait counts from here, so the shot follows the window while the chart still plays (DenseRunMinSpanMs).
            snapshotStepStart = nowMs;
            return false;
        }

        /// <summary>
        /// The steps of <c>--perf-runs</c>: the fast-scroll, search and dense-chart runs one after another from song select, then the
        /// statistics as JSON in the output folder. Each run first does an untimed warm-up pass of the same work, because a run starts
        /// with empty caches (a fresh data folder) and the first pass through code and art pays for them; the numbers are warm.
        /// The run methods log their own lines and record their results.
        /// </summary>
        private void BuildPerfRunSteps()
        {
            bool autoplayWasOn = modManager.IsModActive("autoplay");
            void BackToSongSelect()
            {
                if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                if (modManager.IsModActive("autoplay") != autoplayWasOn) modManager.ToggleMod("autoplay");
            }
            // A pass is one step whose wait is the settle after its run ends (see AdvanceFastScroll), before the next one changes the screen.
            void Pass(bool warmUp, double settleMs, Action start) =>
                snapshotSteps.Add((null, settleMs, () =>
                {
                    perfWarmingUp = warmUp;
                    start();
                }));

            snapshotSteps.Add((null, 1000, () =>
            {
                if (chartList.Items.Count == 0)
                    Console.WriteLine("[WARN] ERR_SNAPSHOT_PERF_NO_CHARTS: the library has no charts, so the runs measure nothing");
            }));
            Pass(warmUp: true, 2000, StartFastScroll);
            Pass(warmUp: false, 2000, StartFastScroll);
            Pass(warmUp: true, 2000, StartSearchRun);
            Pass(warmUp: false, 2000, StartSearchRun);
            Pass(warmUp: true, 300, StartDenseRun);
            snapshotSteps.Add((null, 500, BackToSongSelect));
            Pass(warmUp: false, 300, StartDenseRun);
            snapshotSteps.Add((null, 0, () =>
            {
                perfWarmingUp = false;
                BackToSongSelect();
            }));
            snapshotSteps.Add((null, 0, () => VisualSnapshotReporting.WritePerfRunReport(snapshotDirectory!, perfRunResults)));
            snapshotSteps.Add((null, 300, () => isRunning = false));
        }
    }
}
