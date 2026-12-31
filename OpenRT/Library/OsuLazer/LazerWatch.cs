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

        private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

        private readonly SongLibrary songs;
        private readonly LazerLibrary library;
        private readonly Func<bool> beingRead;
        private readonly Func<TimeSpan> clock;
        private readonly CancellationTokenSource stop = new();
        private Thread? thread;

        private readonly LazerPace following = new();
        private LazerLibrary.LastRead? watched;
        // Which library was counted last, and when to count it again.
        private string? countedIn;
        private LazerPace counting = new();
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
            // Asked for anew with every frame that shows the number, so what nobody looks at any more is not counted later.
            bool countWanted = library.TakeCountWanted();
            if (songs.Paused || scanDue || beingRead()) return;
            LazerLocation place = library.Look();
            using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(songs.Turn, stop.Token);
            try
            {
                if (library.Status.Choice.On) Follow(place, interrupted.Token);
                else Count(place, countWanted, interrupted.Token);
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
                    askedFor = (there, now + LazerPace.AfterUnreadable);
                    scanDue = true;
                }
                elsewhere = true;
                return;
            }
            elsewhere = false;
            askedFor = default;
            if (last == null) return;

            // A scan has read since.
            if (!ReferenceEquals(last, watched)) Note(last, now);
            if (LazerLibrary.StateOf(last.Folder) is not { } state || !following.IsDue(state, now)) return;
            try
            {
                scanDue = library.ReadChanges(last, interrupted);
            }
            finally
            {
                following.Rest(now, clock());
            }
            if (library.Last is { } read) Note(read, clock());
        }

        private void Note(LazerLibrary.LastRead read, TimeSpan now)
        {
            following.Ended(read.State, read.Outcome, now);
            watched = read;
        }

        // The number of songs of a library that is off.
        private void Count(LazerLocation place, bool wanted, CancellationToken interrupted)
        {
            string? folder = place.Presence == LazerPresence.Found ? place.Folder : null;
            if (folder != countedIn)
            {
                countedIn = folder;
                counting = new LazerPace();
            }
            TimeSpan now = clock();
            if (!wanted || folder == null || LazerLibrary.StateOf(folder) is not { } state || !counting.IsDue(state, now)) return;
            try
            {
                LazerReading read = library.Count(folder, interrupted);
                counting.Ended(read.Mark, read.Outcome, clock());
            }
            finally
            {
                counting.Rest(now, clock());
            }
        }

        /// <summary>Ends a reading that runs, and the watch.</summary>
        public void Dispose()
        {
            stop.Cancel();
            if (thread?.Join(StopTimeout) == false) Console.WriteLine("[WARN] ERR_OSU_LAZER_WATCH_STOP: the watch was still reading");
        }
    }
}
