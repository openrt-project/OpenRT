using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRT.Startup
{
    internal enum StartResult
    {
        /// <summary>No other game runs in the data folder, or nobody can tell: this start opens the game.</summary>
        Open,

        /// <summary>The game that runs there has shown its window: this start has nothing left to do.</summary>
        ShownInstead,

        /// <summary>A game runs there that neither showed its window nor ended.</summary>
        NotAnswering
    }

    /// <summary>
    /// The one running game of a data folder. Two would share its database, settings, caches and log. Games with folders of their
    /// own, such as two versions of the game, run side by side.
    /// </summary>
    internal sealed class OnlyGame : IDisposable
    {
        /// <summary>How often a second start looks whether the running game has ended.</summary>
        internal static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(50);

        /// <summary>
        /// How long a second start hears nothing before it tells the player, who sees nothing meanwhile. A game that is starting or
        /// closing says so at once and until its process ends, so silence means that its window hangs, or that it cannot be asked from
        /// here: it runs on another computer, in another Windows session or as administrator. It is as long as closing gives the window
        /// system.
        /// </summary>
        internal static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(10);

        /// <summary>
        /// How long a second start waits in all for a game that says it is closing or starting. By then a closing game has ended: it
        /// ends itself when its own limits have passed, and a few seconds more are for the end of its process.
        /// </summary>
        internal static readonly TimeSpan WaitLimit = Game.LongestClosing + TimeSpan.FromSeconds(5);

        private readonly DataFolderLock folderLock;
        private readonly ShowChannel? channel;

        public StartResult Result { get; }

        private OnlyGame(StartResult result, DataFolderLock folderLock, ShowChannel? channel)
        {
            Result = result;
            this.folderLock = folderLock;
            this.channel = channel;
        }

        /// <summary>
        /// Finds out whether this start may open the game in <paramref name="dataFolder"/>. It writes nothing there but the lock
        /// file. While another game holds the folder, that one is asked to show its window, and waited for while it starts or closes.
        /// </summary>
        /// <param name="requests">Gets the wishes of later starts to see this game's window.</param>
        /// <param name="report">Takes lines for the log, which is not open yet.</param>
        /// <returns>Holds the folder where <see cref="Result"/> is <see cref="StartResult.Open"/>; keep it until the process ends.</returns>
        public static OnlyGame Enter(string dataFolder, ShowRequests requests, Action<string> report)
        {
            var folderLock = new DataFolderLock(dataFolder);
            var clock = Stopwatch.StartNew();
            bool waited = false;
            StartResult result = Decide(folderLock.TryTake, cancel =>
            {
                waited = true;
                LetTheRunningGameTakeTheFocus();
                return ShowChannel.Ask(dataFolder, cancel);
            }, () => clock.Elapsed, Thread.Sleep);

            if (result != StartResult.Open) return new OnlyGame(result, folderLock, null);
            if (folderLock.Problem is { } problem)
            {
                report($"[WARN] ERR_GAME_LOCK_UNAVAILABLE: nothing keeps a second game from opening: {problem}");
                return new OnlyGame(result, folderLock, null);
            }
            if (waited) report($"[INFO] waited {clock.Elapsed.TotalSeconds:F1} s for another OpenRT to close");
            return new OnlyGame(result, folderLock, new ShowChannel(dataFolder, requests, report));
        }

        /// <param name="tryTake">Tries to take the folder.</param>
        /// <param name="ask">Asks the running game for its window (<see cref="ShowChannel.Ask"/>).</param>
        /// <param name="elapsed">The time since the start.</param>
        internal static StartResult Decide(Func<LockResult> tryTake, Func<CancellationToken, Task<ShowAnswer>> ask, Func<TimeSpan> elapsed,
            Action<TimeSpan> pause)
        {
            if (tryTake() != LockResult.Held) return StartResult.Open;

            using var leaving = new CancellationTokenSource();
            try
            {
                Task<ShowAnswer> asking = ask(leaving.Token);
                TimeSpan heardAt = elapsed();
                while (true)
                {
                    pause(LookEvery);
                    if (asking.IsCompleted)
                    {
                        if (asking.Result == ShowAnswer.Shown) return StartResult.ShownInstead;
                        if (asking.Result != ShowAnswer.NotReached) heardAt = elapsed();
                        // Asked again: a game that was starting has its window by now, and a folder that was given back may have gone
                        // to another start, whose window is then the one to show.
                        asking = ask(leaving.Token);
                    }
                    if (tryTake() != LockResult.Held) return StartResult.Open;
                    TimeSpan now = elapsed();
                    if (now - heardAt >= AnswerLimit || now >= WaitLimit) return StartResult.NotAnswering;
                }
            }
            finally
            {
                leaving.Cancel();
            }
        }

        // Windows lets a program come to the front only when the one in front allows it, and that is this start, which the player
        // has just opened. Which process the running game is, it does not know.
        private static void LetTheRunningGameTakeTheFocus()
        {
            const uint AnyProcess = uint.MaxValue;
            if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(AnyProcess);
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllowSetForegroundWindow(uint process);

        /// <summary>Later starts can no longer ask for the window. The folder stays taken until the process has ended.</summary>
        // Whatever still writes at the very end, the log or a thread that closing gave up on, is over only then.
        public void StopListening() => channel?.Dispose();

        /// <summary>Gives the folder back.</summary>
        public void Dispose()
        {
            StopListening();
            folderLock.Dispose();
        }
    }
}
