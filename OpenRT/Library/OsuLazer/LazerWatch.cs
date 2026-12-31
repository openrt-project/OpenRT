using System;
using System.Threading;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// Notices a change of the osu!lazer library while the game is in its menus. Once a second it looks at a few hundred bytes of
    /// osu!'s database; when osu! has saved and is quiet again, it reads what changed, and only when that concerns a song it asks
    /// for a scan. It does nothing while a play, a replay or the loading of one holds the library, and a play that begins ends a
    /// reading that runs.
    /// </summary>
    internal sealed class LazerWatch : IDisposable
    {
        internal static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

        // osu! saves many times while it brings in songs. A reading in between would be out of date at once.
        internal static readonly TimeSpan LongestWaitForQuiet = TimeSpan.FromSeconds(10);

        // After a reading at least this many times what it took, so that a large library in constant change costs little.
        internal const int RestFactor = 4;

        // A library that was busy is tried again soon. The cause of one that could not be read may be this computer, such as a
        // full drive, so it is tried again without a change too, each time after twice as long.
        internal static readonly TimeSpan AfterBusy = TimeSpan.FromSeconds(5);
        internal static readonly TimeSpan AfterUnreadable = TimeSpan.FromMinutes(1);
        internal static readonly TimeSpan LongestAfterUnreadable = TimeSpan.FromMinutes(16);

        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

        private readonly SongLibrary songs;
        private readonly LazerLibrary library;
        private readonly Func<bool> beingRead;
        private readonly Func<TimeSpan> clock;
        private readonly CancellationTokenSource stop = new();
        private Thread? thread;

        private LazerLibrary.LastRead? watched;
        private LazerMark? seen;
        private TimeSpan? changedAt;
        private TimeSpan restUntil;
        private TimeSpan? tryAgainAt;
        private TimeSpan tryAgainAfter = AfterUnreadable;
        private bool elsewhere;
        private (string? Folder, TimeSpan Again) askedFor;
        private volatile bool scanDue;

        /// <param name="beingRead">Whether a scan runs or is due, which brings the songs up to date itself.</param>
        /// <param name="clock">The time since some moment.</param>
        public LazerWatch(SongLibrary songs, LazerLibrary library, Func<bool> beingRead, Func<TimeSpan> clock)
        {
            this.songs = songs;
            this.library = library;
            this.beingRead = beingRead;
            this.clock = clock;
        }

        /// <summary>Whether songs of osu! have changed since the last scan. It says so once, so the caller starts a scan.</summary>
        public bool TakeScanDue()
        {
            if (!scanDue) return false;
            scanDue = false;
            return true;
        }

        public void Start()
        {
            thread = new Thread(Run) { Name = "OpenRT osu!lazer watch", IsBackground = true, Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        private void Run()
        {
            while (songs.WaitForTurn(stop.Token))
            {
                try
                {
                    Step();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A fault left on this thread would end the game, and the next look may go well.
                    Console.WriteLine($"[WARN] ERR_OSU_LAZER_WATCH: {ex.GetType().Name}");
                }
                if (stop.Token.WaitHandle.WaitOne(Every)) return;
            }
        }

        /// <summary>One look, and a reading when it is time for one.</summary>
        internal void Step()
        {
            if (songs.Paused || scanDue || beingRead()) return;
            LazerLocation place = library.Look();
            using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(songs.Turn, stop.Token);
            try
            {
                if (!library.Status.Choice.On) library.CountIfWanted(interrupted.Token);
                else Follow(place, interrupted.Token);
            }
            catch (OperationCanceledException)
            {
                // A play began. The change is still there afterwards.
            }
        }

        private void Follow(LazerLocation place, CancellationToken interrupted)
        {
            LazerLibrary.LastRead? last = library.Last;
            string? there = place.Presence == LazerPresence.Found ? place.Folder : null;
            TimeSpan now = clock();
            if (there != last?.Folder)
            {
                // Twice, because osu! has no database for a moment while it tidies it up. A scan that failed leaves things as they
                // are, and is not asked for again at once.
                if (elsewhere && (there != askedFor.Folder || now >= askedFor.Again))
                {
                    askedFor = (there, now + AfterUnreadable);
                    scanDue = true;
                }
                elsewhere = true;
                return;
            }
            elsewhere = false;
            askedFor = default;
            if (last == null) return;

            if (!ReferenceEquals(last, watched)) Watch(last, now);
            if (LazerLibrary.StateOf(last.Folder) is not { } state) return;

            bool tryAgain = now >= tryAgainAt;
            if (state == last.State && !tryAgain)
            {
                changedAt = null;
                return;
            }
            if (state != last.State)
            {
                bool quiet = state == seen;
                seen = state;
                changedAt ??= now;
                if (!quiet && now - changedAt < LongestWaitForQuiet) return;
            }
            if (now < restUntil) return;

            try
            {
                scanDue = library.ReadChanges(last, interrupted);
            }
            finally
            {
                TimeSpan end = clock();
                restUntil = end + RestFactor * (end - now);
            }
            if (library.Last is { } read) Watch(read, clock());
        }

        private void Watch(LazerLibrary.LastRead read, TimeSpan now)
        {
            if (read.Outcome == LazerOutcome.Unreadable && watched?.Outcome == LazerOutcome.Unreadable)
                tryAgainAfter = tryAgainAfter * 2 < LongestAfterUnreadable ? tryAgainAfter * 2 : LongestAfterUnreadable;
            else tryAgainAfter = AfterUnreadable;
            tryAgainAt = read.Outcome switch
            {
                LazerOutcome.Busy => now + AfterBusy,
                LazerOutcome.Unreadable => now + tryAgainAfter,
                _ => null
            };
            watched = read;
            changedAt = null;
        }

        /// <summary>Ends a reading that runs, and the watch.</summary>
        public void Dispose()
        {
            stop.Cancel();
            if (thread?.Join(StopTimeout) == false) Console.WriteLine("[WARN] ERR_OSU_LAZER_WATCH_STOP: the watch was still reading");
        }
    }
}
