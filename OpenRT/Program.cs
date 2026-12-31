using System;
using System.Runtime;
using System.Runtime.InteropServices;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Graphics;
using OpenRT.Library.OsuLazer;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Snapshots;
using OpenRT.Startup;
using OpenRT.UI.Preview;

namespace OpenRT
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            // The game's own second process, which reads a copy of another game's library and must open nothing of this one.
            if (LazerReadCommand.IsCommand(args))
            {
                Environment.ExitCode = LazerReadCommand.Run(args);
                return;
            }

            if (args.Length > 0 && args[0] == "--capture-ui")
            {
                if (args.Length < 2)
                {
                    Console.WriteLine("[ERROR] ERR_CAPTURE_USAGE: OpenRT --capture-ui <output folder> [scene name filter]");
                    Environment.ExitCode = 64;
                    return;
                }
                Environment.ExitCode = UiCapture.Run(args[1], args.Length > 2 ? args[2] : null);
                return;
            }

            // Comparing two shot folders and approving a baseline need no window.
            if (SnapshotCommand.IsOffline(args))
            {
                Environment.ExitCode = SnapshotCommand.RunOffline(args, AppContext.BaseDirectory, Environment.GetEnvironmentVariable, Console.WriteLine);
                return;
            }

            // The commands for whoever writes the game's words.
            if (TextCommand.IsCommand(args))
            {
                Environment.ExitCode = TextCommand.Run(args, AppContext.BaseDirectory, Console.WriteLine);
                return;
            }

            // The difficulty of a folder's maps, written for a program that lists maps.
            if (MapRatingsCommand.IsCommand(args))
            {
                Environment.ExitCode = MapRatingsCommand.Run(args, AppContext.BaseDirectory, Console.WriteLine, Console.Error.WriteLine);
                return;
            }

            // Visual snapshots: a quality check that plays through the real game's screens in a window and
            // saves one PNG per screen into the folder, then exits (like screenshot tests in a CI pipeline).
            // Performance runs (--perf-runs) are the timed part of that check, written as JSON.
            // --settle-verify proves each settled shot equals a shot taken at the step's full wait; it is slow, so a run asks for it.
            const string SettleVerifySwitch = "--settle-verify";
            bool verifySettled = args.Contains(SettleVerifySwitch);
            if (verifySettled) args = args.Where(a => a != SettleVerifySwitch).ToArray();
            SnapshotRunPlan? run = null;
            if (SnapshotCommand.IsRun(args))
            {
                int refused = SnapshotCommand.Prepare(args, AppContext.BaseDirectory, Environment.GetEnvironmentVariable, Console.WriteLine, out run);
                if (run == null)
                {
                    Environment.ExitCode = refused;
                    return;
                }
            }
            if (verifySettled && run?.Mode != SnapshotMode.VisualSnapshots)
            {
                Console.WriteLine("[ERROR] ERR_VISUAL_SNAPSHOTS_USAGE: --settle-verify needs --visual-snapshots: OpenRT --visual-snapshots <output folder> [name filter] --settle-verify");
                Environment.ExitCode = 64;
                return;
            }

            // Storage warnings explain why the data landed where it did, so they wait for the log file to open.
            // A run of this kind starts from an empty data folder unless OPENRT_DATA_DIR names a usable one (StorageKind.Override). A
            // relative or unwritable value makes the resolution fall back to the player's own folder, so any other kind is replaced by
            // a fresh folder: the run can never read or change a player's settings, caches or logs.
            var storageWarnings = new List<string>();
            var resolved = UserStorage.Resolve(AppContext.BaseDirectory, storageWarnings.Add);
            var storage = run != null ? SnapshotDataFolder.ForRun(resolved, AppContext.BaseDirectory, storageWarnings.Add) : resolved;

            // Before anything in the folder is opened: a second start must not touch the log, the settings and the database of the
            // running game. Snapshot and performance runs are not the player's game and may run beside it.
            var showRequests = new ShowRequests();
            OnlyGame? onlyGame = null;
            if (run == null)
            {
                onlyGame = OnlyGame.Enter(storage.Root, showRequests, storageWarnings.Add);
                if (onlyGame.Result != StartResult.Open)
                {
                    LeaveToTheRunningGame(onlyGame.Result, storage.Root);
                    return;
                }
            }

            LogFile.Start(storage.Root);
            var errorWatch = run != null ? ConsoleErrorWatch.Install() : null;
            if (run != null) AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
            // Update and draw thread crashes end the process through stderr, which a Windows build has nowhere to show.
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.WriteLine($"[ERROR] ERR_UNHANDLED_EXCEPTION: {e.ExceptionObject}");
            Console.WriteLine($"[INFO] Starting OpenRT {GameVersion.Current} on {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}");
            storageWarnings.ForEach(Console.WriteLine);
            Console.WriteLine($"[INFO] data folder: {storage.Root} ({storage.Kind.ToString().ToLowerInvariant()})");
            TextStore.Load();
            // A full collection that stops the game takes longer the larger the library is, up to a second. In this mode the
            // collector does that work beside the game unless memory runs short, at the cost of a somewhat larger heap.
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            bool crashed = false;
            Game? game = null;

            void Crashed(Exception ex)
            {
                crashed = true;
                Console.WriteLine($"[ERROR] Unhandled exception in OpenRT: {ex}");
            }

            // What follows the game. A closing that does not come back runs it too, from the thread that noticed, and ends there.
            void Leave(bool stuck)
            {
                if (run != null)
                {
                    int exit = SnapshotCommand.Finish(run, errorWatch, crashed, Console.WriteLine);
                    Environment.ExitCode = exit;
                    if (storage.Kind == StorageKind.Snapshot)
                    {
                        // A failed run keeps its data folder: the log inside it is what explains the failure. The open log file would
                        // block deleting the folder on Windows, so a passed run closes it first.
                        if (exit == 0)
                        {
                            LogFile.Stop();
                            Console.WriteLine(SnapshotDataFolder.TryDelete(storage)
                                ? $"[INFO] removed the data folder {storage.Root}"
                                : $"[INFO] kept the data folder {storage.Root}");
                        }
                        else
                        {
                            Console.WriteLine($"[INFO] kept the data folder {storage.Root}");
                        }
                    }
                }

                // The folder is free for the next start when the process ends, and Windows does not let that one move a log that is
                // still open.
                onlyGame?.StopListening();
                LogFile.Stop();

                // On Linux, libbass tears down ALSA from its own unload code at process exit and crashes in
                // dlclose (SIGSEGV after the game has shut down). The game has disposed everything above, so
                // end the process without running native unload code. Windows ends the same way: a driver whose unload code
                // waits for ever would leave a game without a window that keeps the next one from starting. So does a game on a
                // Mac that a driver held up, where a thread left inside can hold what the unload code waits for.
                if (stuck || !OperatingSystem.IsMacOS())
                {
                    Console.Out.Flush();
                    EndWithoutUnloading(Environment.ExitCode);
                }
            }

            // Linux and macOS end a session with SIGTERM, which cuts off a process that does not take it, in the middle of a save as
            // well. So it is taken until the process ends, not only while the game runs. Windows has no such signal for a window.
            // A snapshot run has nothing to save, and one that is cut short must not end as if it had passed.
            using var sigterm = OperatingSystem.IsWindows()
                ? null
                : PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => signal.Cancel = run == null && game?.QuitForSigterm() == true);

            try
            {
                game = new Game(storage, run?.OutputFolder, run?.Filter, verifySettled, perfRuns: run?.Mode == SnapshotMode.PerfRuns)
                {
                    EndStuckProcess = () => Leave(stuck: true),
                    ShowRequests = showRequests
                };
                RunThenClose(game, game.Run, Crashed);
            }
            catch (Exception ex)
            {
                Crashed(ex);
            }

            Leave(stuck: game is { GraphicsLeftBehind: true } or { SoundLeftBehind: true });
            GC.KeepAlive(onlyGame);
        }

        // A second start opens no window and no log of its own: the game that runs in the folder has both.
        private static void LeaveToTheRunningGame(StartResult result, string dataFolder)
        {
            if (result == StartResult.ShownInstead)
            {
                Console.WriteLine($"[INFO] OpenRT is already open with the data folder {dataFolder}; it was asked to show its window");
                return;
            }
            Console.WriteLine($"[ERROR] ERR_GAME_ALREADY_OPEN: another OpenRT holds the data folder {dataFolder} and does not answer");
            Environment.ExitCode = 1;
            ErrorDialog.ShowNote(IntPtr.Zero, Texts.Messages.AlreadyOpenTitle(), Texts.Messages.AlreadyOpen());
        }

        /// <summary>
        /// Runs <paramref name="run"/> and then closes <paramref name="game"/>. A crash of the run is reported before closing
        /// begins: a closing that hangs ends the process from another thread, and the reason would go unsaid.
        /// </summary>
        internal static void RunThenClose(IDisposable game, Action run, Action<Exception> crashed)
        {
            using (game)
            {
                try
                {
                    run();
                }
                catch (Exception ex)
                {
                    crashed(ex);
                }
            }
        }

        private static void EndWithoutUnloading(int status)
        {
            if (OperatingSystem.IsWindows()) TerminateProcess(GetCurrentProcess(), (uint)status);
            else ExitImmediately(status);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "_exit")]
        private static extern void ExitImmediately(int status);
    }
}
