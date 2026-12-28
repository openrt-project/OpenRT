using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using ManagedBass;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Framework.Bindables;
using OpenRT.Graphics;
using OpenRT.Startup;
using OpenRT.Storage;
using OpenRT.Threading;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;
using Veldrid.Sdl2;

namespace OpenRT.Tests
{
    /// <summary>
    /// The end of the game: drawing stops before the graphics device goes and the window goes last, and a game that was closed
    /// ends whatever the driver does, with its data saved.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class GameClosingTests
    {
        private string dir = null!;

        // The game TearDown has to end, and its thread. A test that ends its game in every case by itself leaves this empty.
        private (Game Game, Thread Thread)? running;

        [OneTimeSetUp]
        public void OneTimeSetUp() => UiCapture.EnsureVulkanLoader();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-closing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            // After a failure the game may still run. It would go on reading the window events of the tests that follow, keep its
            // window open beside theirs, and save into the folder that is deleted next.
            var ending = running;
            running = null;
            try
            {
                if (ending is { } left)
                {
                    Set(left.Game, "isRunning", false);
                    if (left.Thread.Join(HangGuard.Limit)) ReleaseWhatClosingLeft(left.Game);
                    else TestContext.Out.WriteLine(HangGuard.Message("the game to end"));
                }
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    TestContext.Out.WriteLine($"left {dir}: {ex.Message}");
                }
            }
        }

        // On a busy machine the last frame can take longer than closing waits for it, and closing then rightly leaves the window
        // to the end of the process. The process of the tests goes on, though, and SDL sends a quit request only when the last
        // window is asked to close, so a window that stays would take that request from the tests that follow. A renderer that is
        // gone means that closing only gave up on the end of an OpenGL context: its device is gone too, and nothing is left here
        // that tells when its thread ends.
        private static void ReleaseWhatClosingLeft(Game game)
        {
            if (!game.GraphicsLeftBehind || Get<bool>(Get<VeldridRenderer>(game, "renderer"), "disposed")) return;
            var drawing = Get<ThreadRunner>(game, "threadRunner").DrawThread;
            HangGuard.Until(() => !drawing.IsAbandoned, "the last frame to end");
            // The driver may never answer, and in a test no limit of the game ends this wait.
            var release = typeof(Game).GetMethod("ReleaseGraphics", BindingFlags.NonPublic | BindingFlags.Instance)!;
            HangGuard.Wait("the graphics left behind to go", Task.Run(() => release.Invoke(game, null)));
        }

        public enum CloseRequest
        {
            CloseButton,
            SystemQuit
        }

        // The whole game, with its window, device and draw thread.
        [Test]
        public void AWindowAskedToCloseDuringAFrameIsDestroyedAfterDrawingAndTheDevice(
            [Values(GraphicsBackend.OpenGL, GraphicsBackend.Vulkan)] GraphicsBackend backend,
            [Values] CloseRequest request)
        {
            if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("OPENRT_TESTS_DRAW") != "1"
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
                Assert.Ignore("Needs a Linux display and OPENRT_TESTS_DRAW=1.");

            var shownOn = new List<Thread>();
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary))
            {
                Backend = backend,
                ShowWindow = shown =>
                {
                    shownOn.Add(Thread.CurrentThread);
                    DesktopWindow.BringToFront(shown);
                }
            };
            bool ended = false;
            game.EndStuckProcess = () => Volatile.Write(ref ended, true);
            Exception? failure = null;
            bool visibleWhenSaving = true;
            var thread = new Thread(() =>
            {
                try
                {
                    using (game)
                    {
                        game.Run();
                        // Closing saves what is left in Dispose, which follows.
                        visibleWhenSaving = Get<Sdl2Window>(game, "window").Visible;
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            })
            { IsBackground = true, Name = "game under test" };
            thread.Start();
            running = (game, thread);
            HangGuard.Until(() => failure != null || Get<bool>(game, "firstFrameLogged"), "the first frame");
            Assert.That(failure, Is.Null);
            HangGuard.Until(() => !thread.IsAlive || Get<bool>(game.ShowRequests, "started"), "the window's thread to take requests");
            Assert.That(failure, Is.Null);

            // Another start of the game asks from a thread of its own; only the thread that made the window may touch it. That
            // thread answers after it has read the events that came while the game started. A resize that comes later would
            // wait for the held frame, and the test would fail at its limit.
            var asked = game.ShowRequests.Ask();
            HangGuard.Wait("the window to be shown", asked);
            Assert.That(asked.Result, Is.EqualTo(ShowAnswer.Shown));
            Assert.That(shownOn, Is.EqualTo(new[] { thread }));

            var window = Get<Sdl2Window>(game, "window");
            var runner = Get<ThreadRunner>(game, "threadRunner");
            var renderer = Get<VeldridRenderer>(game, "renderer");
            var device = Get<GraphicsDevice>(game, "graphicsDevice");
            Assert.That(device.BackendType, Is.EqualTo(backend));
            Thread? contextThread = null;
            // The call waits for the thread of the context without a limit, and that thread may be stuck in the driver.
            if (device.GetOpenGLInfo(out var gl))
                HangGuard.Wait("the thread of the OpenGL context to answer",
                    Task.Run(() => gl.ExecuteOnGLThread(() => contextThread = Thread.CurrentThread)));
            Assert.That(contextThread == null, Is.EqualTo(backend != GraphicsBackend.OpenGL));
            int destroyed = 0;
            bool drawingAtDestroy = true, rendererLeft = true, deviceLeft = true, contextHeld = true;
            window.Closing += () =>
            {
                destroyed++;
                drawingAtDestroy = runner.DrawThread.IsActive || runner.DrawThread.IsAbandoned;
                rendererLeft = !Get<bool>(renderer, "disposed");
                deviceLeft = !device.PointSampler.IsDisposed;
                contextHeld = contextThread?.IsAlive == true;
            };

            // A frame notes its time and then takes this lock, so holding it keeps the draw thread inside a frame. It is taken
            // between two frames: one that is already past it ends by itself, and the window rightly goes after that.
            object insideAFrame = Get<object>(game, "frameProbeSync");
            object frame = Get<object>(game, "graphicsLock");
            long lastFrame;
            var limit = HangGuard.Limit;
            // One wait instead of many short tries, which could miss the moment between two frames again and again.
            if (!Monitor.TryEnter(frame, limit)) HangGuard.Fail("the frame under way to end", limit);
            try
            {
                lastFrame = Get<long>(game, "lastDrawTicks");
                Monitor.Enter(insideAFrame);
            }
            finally
            {
                Monitor.Exit(frame);
            }
            try
            {
                HangGuard.Until(() => !runner.DrawThread.IsActive || Get<long>(game, "lastDrawTicks") != lastFrame, "a frame to begin");
                Assert.That(runner.DrawThread.IsActive, Is.True, "the draw thread ended before a frame could be held");

                Push(request, window);

                HangGuard.Until(() => !runner.DrawThread.IsRunning || !window.Exists, "the game to take the request");
                // Drawing was told to stop, and the window's thread waits for the frame. One that did not wait would take the
                // window from view in the next moment, and the sleep gives it the time for that. It stays far below
                // GameThread.StopTimeoutMs, after which closing rightly gives the frame up.
                Thread.Sleep(200);
                Assert.Multiple(() =>
                {
                    Assert.That(runner.DrawThread.IsAbandoned, Is.False, "the frame was held for longer than closing waits for one");
                    Assert.That(window.Exists, Is.True, "the window was destroyed while a frame was drawn into it");
                    Assert.That(window.Visible, Is.True, "the window went from view while a frame was drawn into it");
                });
            }
            finally
            {
                Monitor.Exit(insideAFrame);
                // Ends a game that did not take the request, so that the test fails and does not hang.
                typeof(Game).GetField("isRunning", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, false);
                HangGuard.Until(() => !thread.IsAlive, "the game to end");
            }

            Assert.Multiple(() =>
            {
                Assert.That(failure, Is.Null);
                Assert.That(destroyed, Is.EqualTo(1), "the window goes once");
                Assert.That(window.Exists, Is.False);
                Assert.That(visibleWhenSaving, Is.False, "the window stayed in view while the game saved");
                Assert.That(contextHeld, Is.False, "the OpenGL context still had its thread when the window went");
                Assert.That(drawingAtDestroy, Is.False, "drawing had not ended when the window went");
                Assert.That(rendererLeft, Is.False, "the renderer was left when the window went");
                Assert.That(deviceLeft, Is.False, "the graphics device was left when the window went");
                Assert.That(ended, Is.False, "a normal close must not end the process by force");
            });
            var late = game.ShowRequests.Ask();
            HangGuard.Wait("a game that has ended to answer", late);
            Assert.That(late.Result, Is.EqualTo(ShowAnswer.Closing), "a start that comes now has to wait for the end");
        }

        // The whole game again, with a ruleset that is being edited and something that still waits to be saved.
        private void WhileARulesetHasUnsavedEdits(Action<Game, RulesetEditorScreen, Sdl2Window, Thread> then)
        {
            if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("OPENRT_TESTS_DRAW") != "1"
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
                Assert.Ignore("Needs a Linux display and OPENRT_TESTS_DRAW=1.");

            var game = new Game(new StorageLocation(dir, StorageKind.Temporary)) { Backend = GraphicsBackend.Vulkan };
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (game) game.Run();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            })
            { IsBackground = true, Name = "game under test" };
            thread.Start();
            running = (game, thread);
            HangGuard.Until(() => failure != null || Get<bool>(game, "firstFrameLogged"), "the first frame");
            Assert.That(failure, Is.Null);
            var editor = Get<RulesetEditorScreen>(game, "rulesetEditor");
            editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Own");
            editor.SetDescription("not saved yet");
            EnqueueSave(Get<DatabaseWriteQueue>(game, "dbWriteQueue"));

            then(game, editor, Get<Sdl2Window>(game, "window"), thread);

            HangGuard.Until(() => !thread.IsAlive, "the game to end");
            Assert.That(failure, Is.Null);
            Assert.That(SavedRows(), Is.EqualTo(1), "closing saves what waits to be saved");
        }

        [Test]
        public void TheCloseButtonAsksAboutUnsavedEditsOnceAndTheAnswerEndsTheGame() =>
            WhileARulesetHasUnsavedEdits((game, editor, window, _) =>
            {
                PressCloseButton(game, editor, window);

                editor.HandleKey(Key.Right, ModifierKeys.None);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });

        [Test]
        public void AQuitOfTheSystemEndsTheGameWithoutAnAnswer([Values] bool questionOpen) =>
            WhileARulesetHasUnsavedEdits((game, editor, window, thread) =>
            {
                if (questionOpen) PressCloseButton(game, editor, window);
                Push(CloseRequest.SystemQuit, window);

                HangGuard.Until(() => !Get<bool>(game, "isRunning") || (!questionOpen && editor.HasDialog), "the game to take the request");
                Assert.That(Get<bool>(game, "isRunning"), Is.False, "the system waits for no answer");
                Assert.That((editor.IsOpen, editor.HasDialog), Is.EqualTo((true, questionOpen)));
            });

        // A process of its own, because the signal goes to a whole process.
        [Test]
        public void AGameToldToEndByASignalSavesFirst([Values] bool signalsKeepComing)
        {
            if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("OPENRT_TESTS_DRAW") != "1"
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
                Assert.Ignore("Needs a Linux display and OPENRT_TESTS_DRAW=1.");

            var start = new ProcessStartInfo("dotnet", [typeof(Game).Assembly.Location]);
            start.Environment["OPENRT_DATA_DIR"] = dir;
            using var game = Process.Start(start)!;
            try
            {
                string log = Path.Combine(dir, "Logs", "openrt.log");
                HangGuard.Until(() => game.HasExited || (File.Exists(log) && ReadOpenFile(log).Contains("first frame drawn")), "the first frame");
                Assert.That(game.HasExited, Is.False, "the game did not start");
                string unmerged = OpenRtDatabase.PathIn(dir) + "-wal";
                Assert.That(File.Exists(unmerged), Is.True, "a running game keeps its latest writes beside the database");

                Assert.That(Signal(game.Id, Sigterm), Is.EqualTo(0));
                // Many more follow through all of closing, the save and the last moments of the process too. They stop far below
                // the limit, after which a signal is meant to end the process; a slow machine only gets fewer.
                var since = Stopwatch.StartNew();
                while (signalsKeepComing && !game.HasExited && since.ElapsedMilliseconds < Game.AnswerLimitMs / 5)
                {
                    Signal(game.Id, Sigterm);
                    Thread.Sleep(1);
                }
                HangGuard.Until(() => game.HasExited, "the game to end");

                Assert.That(game.ExitCode, Is.EqualTo(0), "the game was cut off");
                Assert.That(File.Exists(unmerged), Is.False, "closing the database takes the writes into it");
            }
            finally
            {
                if (!game.HasExited) game.Kill();
            }
        }

        [Test]
        public void ASignalDuringASlowSaveIsTakenUntilTheLimit()
        {
            using var saving = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            long now = 1_000;
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary)) { CloseClockMs = () => now };
            SaveOnClose(game, () =>
            {
                saving.Set();
                release.Wait();
            });
            var closing = new Thread(game.Dispose) { IsBackground = true };
            try
            {
                closing.Start();
                HangGuard.Wait(saving, "the save to begin");

                // The player closed the game, and only now the session ends.
                Assert.That(game.QuitForSigterm(), Is.True);
                Assert.That(game.QuitForSigterm(), Is.True, "a second one at once");
                now += Game.AnswerLimitMs;
                Assert.That(game.QuitForSigterm(), Is.True, "a second one at the limit");
                now++;
                Assert.That(game.QuitForSigterm(), Is.False, "a game that is stuck can still be ended");
            }
            finally
            {
                release.Set();
                HangGuard.Until(() => !closing.IsAlive, "the game to close");
            }
            Assert.That(SavedRows(), Is.EqualTo(1));
        }

        private const int Sigterm = 15;

        [DllImport("libc", EntryPoint = "kill")]
        private static extern int Signal(int process, int signal);

        private static string ReadOpenFile(string path)
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }

        // The close button as a desktop reports it. SDL makes its own events of that, the quit request behind the close request
        // among them, and only the first may count.
        private static void PressCloseButton(Game game, RulesetEditorScreen editor, Sdl2Window window)
        {
            int quits = 0;
            SDLEventHandler count = (ref SDL_Event e) =>
            {
                if (e.type == SDL_EventType.Quit) Interlocked.Increment(ref quits);
            };
            Sdl2Events.Subscribe(count);
            try
            {
                X11CloseButton.Press(window.SdlWindowHandle);
                HangGuard.Until(() => editor.HasDialog || !Get<bool>(game, "isRunning"), "the game to take the request");
            }
            finally
            {
                Sdl2Events.Unsubscribe(count);
            }

            Assert.That(Get<bool>(game, "isRunning"), Is.True, "the game closed without a question");
            Assert.That(quits, Is.EqualTo(1), "SDL sends a quit request with the close request");
            Assert.That((editor.IsOpen, editor.IsDirty), Is.EqualTo((true, true)));
        }

        [Test]
        public void ADrawThreadThatNeverComesBackDoesNotKeepTheGameOpen()
        {
            using var release = new ManualResetEventSlim();
            using var inFrame = new ManualResetEventSlim();
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            bool ended = false;
            game.EndStuckProcess = () => Volatile.Write(ref ended, true);
            var runner = new ThreadRunner(_ => { }, _ => { }, _ =>
            {
                inFrame.Set();
                release.Wait();
            });
            Set(game, "threadRunner", runner);
            SaveOnClose(game);
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas != null) Set(game, "renderer", canvas.Renderer);

            var closing = new Thread(game.Dispose) { IsBackground = true };
            try
            {
                runner.Start();
                HangGuard.Until(() => inFrame.IsSet, "a frame to begin");
                closing.Start();

                Assert.That(closing.Join(TimeSpan.FromSeconds(60)), Is.True, "closing waited for the draw thread without a limit");
                Assert.Multiple(() =>
                {
                    Assert.That(SavedRows(), Is.EqualTo(1), "what waited to be saved is saved");
                    Assert.That(game.GraphicsLeftBehind, Is.True, "the device must be left alone while a frame is drawn");
                    if (canvas != null) Assert.That(Get<bool>(canvas.Renderer, "disposed"), Is.False);
                    Assert.That(ended, Is.False, "the caller ends the process, once it has done its own part");
                });
            }
            finally
            {
                release.Set();
                if (closing.IsAlive) closing.Join(TimeSpan.FromSeconds(30));
            }
        }

        [Test]
        public void ASoundOutputThatIsBeingOpenedDoesNotKeepTheGameOpen([Values] bool firstOutput)
        {
            var defaultDevice = AudioManager.DefaultDevice;
            // No computer has as many devices.
            if (firstOutput) AudioManager.DefaultDevice = 99;
            var audio = new AudioManager();
            AudioManager.DefaultDevice = defaultDevice;
            if (!firstOutput && !audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            using var slow = new SlowOutput(audio);
            var track = firstOutput ? null : audio.LoadTrack(PcmAudio.NewWave(44100, 1, 44100));
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            bool ended = false;
            game.EndStuckProcess = () => Volatile.Write(ref ended, true);
            Set(game, "audioManager", audio);
            Set(game, "currentTrack", track!);
            SaveOnClose(game);
            var closing = new Thread(game.Dispose) { IsBackground = true };
            try
            {
                if (!firstOutput)
                {
                    audio.UseDevice();
                    Assert.That(Bass.Pause(), Is.True);
                    Assert.That(audio.FollowOutput(), Is.True);
                }
                audio.RestoreOutput(0);
                slow.WaitForAttempt();

                closing.Start();
                HangGuard.Until(() => !closing.IsAlive, "the game to close");

                Assert.Multiple(() =>
                {
                    Assert.That((audio.IsOpeningOutput, game.SoundLeftBehind), Is.EqualTo((true, true)), "closing waited for the driver");
                    Assert.That(SavedRows(), Is.EqualTo(1), "what waited to be saved is saved");
                    Assert.That(ended, Is.False, "nothing had to end the process by force");
                    if (track != null) Assert.That(Bass.ChannelGetInfo(track.ChannelHandle, out _), Is.True, "the output still has its track");
                });
            }
            finally
            {
                slow.LetGo();
                audio.UseDevice();
                Bass.Start();
                audio.Dispose();
            }
        }

        [Test]
        public void ADeviceThatDoesNotAnswerEndsTheProcessAfterEverythingIsSaved()
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary))
            {
                GraphicsLimit = TimeSpan.FromMilliseconds(300)
            };
            Set(game, "renderer", canvas!.Renderer);
            SaveOnClose(game);

            // Releasing the renderer takes this lock, so holding it stands for a device that does not answer.
            AssertEndedWhileHeld(game, Get<object>(canvas.Renderer.FontAtlas, "glyphSync"));
        }

        [Test]
        public void AWaitInClosingThatNeverReturnsEndsTheProcess()
        {
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary))
            {
                ClosingLimit = TimeSpan.FromSeconds(10)
            };
            SaveOnClose(game);

            AssertEndedWhileHeld(game, Get<object>(game, "storyboardLock"));
        }

        [Test]
        public void AWindowSystemThatDoesNotAnswerEndsTheProcessAfterSaving()
        {
            using var release = new ManualResetEventSlim();
            var game = new Game(new StorageLocation(dir, StorageKind.Temporary))
            {
                HideLimit = TimeSpan.FromMilliseconds(300)
            };
            // The store's own timer would not write this change for a long time, so only closing writes it.
            using var settings = new SettingsStore(dir, _ => { });
            var setting = new Bindable<string>("as loaded");
            settings.Bind("test.closing", setting, saveDelayMs: 10 * 60 * 1000);
            setting.Value = "changed just before closing";
            Set(game, "settings", settings);
            bool savedAtEnd = false;
            game.EndStuckProcess = () =>
            {
                savedAtEnd = File.Exists(settings.FilePath) && File.ReadAllText(settings.FilePath).Contains(setting.Value);
                release.Set();
            };

            // Waiting stands for a window system that does not answer.
            var hiding = new Thread(() => game.HideWithin(release.Wait)) { IsBackground = true };
            try
            {
                hiding.Start();
                Assert.That(hiding.Join(TimeSpan.FromSeconds(60)), Is.True, "nothing ended a hide that did not return");
                Assert.That(savedAtEnd, Is.True, "the process may only end once everything is saved");
            }
            finally
            {
                release.Set();
                hiding.Join(TimeSpan.FromSeconds(30));
            }
        }

        [Test]
        public void ACrashIsReportedBeforeClosingBegins()
        {
            var happened = new List<string>();

            Program.RunThenClose(new Closes(() => happened.Add("closing")),
                () => throw new InvalidOperationException("the run failed"),
                ex => happened.Add(ex.Message));

            Assert.That(happened, Is.EqualTo(new[] { "the run failed", "closing" }));
        }

        private sealed class Closes(Action close) : IDisposable
        {
            public void Dispose() => close();
        }

        // Closes the game while another thread holds a lock closing needs. Ending the process stands for letting the lock go.
        private void AssertEndedWhileHeld(Game game, object held)
        {
            using var taken = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            int savedAtEnd = -1;
            game.EndStuckProcess = () =>
            {
                savedAtEnd = SavedRows();
                release.Set();
            };
            var holder = new Thread(() =>
            {
                lock (held)
                {
                    taken.Set();
                    release.Wait();
                }
            })
            { IsBackground = true };
            holder.Start();
            HangGuard.Until(() => taken.IsSet, "the lock to be taken");

            var closing = new Thread(game.Dispose) { IsBackground = true };
            try
            {
                closing.Start();
                Assert.That(closing.Join(TimeSpan.FromSeconds(60)), Is.True, "nothing ended a closing that waited without a limit");
                Assert.That(savedAtEnd, Is.EqualTo(1), "the process may only end once everything is saved");
            }
            finally
            {
                release.Set();
                holder.Join();
                if (closing.IsAlive) closing.Join(TimeSpan.FromSeconds(30));
            }
        }

        // A database with one write that is still waiting when closing begins.
        private void SaveOnClose(Game game, Action? whileSaving = null)
        {
            var database = OpenRtDatabase.Open(dir);
            var writes = new DatabaseWriteQueue(database);
            EnqueueSave(writes, whileSaving);
            Set(game, "database", database);
            Set(game, "dbWriteQueue", writes);
        }

        private static void EnqueueSave(DatabaseWriteQueue writes, Action? whileSaving = null) =>
            Assert.That(writes.TryEnqueue((connection, transaction) =>
            {
                Thread.Sleep(200);
                whileSaving?.Invoke();
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "CREATE TABLE saved_on_close (n INTEGER); INSERT INTO saved_on_close VALUES (1);";
                command.ExecuteNonQuery();
            }), Is.True);

        private int SavedRows()
        {
            using var database = OpenRtDatabase.Open(dir, writable: false);
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM saved_on_close;";
            try
            {
                return Convert.ToInt32(command.ExecuteScalar());
            }
            catch (SqliteException)
            {
                return 0;
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int PushEvent(ref SDL_Event e);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint GetWindowId(IntPtr window);

        // What SDL queues for the window's close button (Alt+F4 as well), and for a quit request of the system.
        private static void Push(CloseRequest request, Sdl2Window window)
        {
            var e = new SDL_Event { type = SDL_EventType.Quit };
            if (request == CloseRequest.CloseButton)
                Unsafe.As<SDL_Event, SDL_WindowEvent>(ref e) = new SDL_WindowEvent
                {
                    type = SDL_EventType.WindowEvent,
                    windowID = Sdl2Native.LoadFunction<GetWindowId>("SDL_GetWindowID")(window.SdlWindowHandle),
                    @event = SDL_WindowEventID.Close
                };
            Assert.That(Sdl2Native.LoadFunction<PushEvent>("SDL_PushEvent")(ref e), Is.EqualTo(1), "SDL took no event");
        }

        private static FieldInfo Field(object of, string name) =>
            of.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private static T Get<T>(object of, string name) => (T)Field(of, name).GetValue(of)!;

        private static void Set(object of, string name, object value) => Field(of, name).SetValue(of, value);
    }
}
