using System;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Graphics;
using OpenRT.Startup;
using OpenRT.Threading;
using Veldrid;
using Veldrid.Sdl2;

namespace OpenRT
{
    // The end of the graphics: drawing stops, the window goes from view, then the device goes, and the window goes last. No step
    // of it, and nothing else in closing, may keep a game that was closed running.
    public partial class Game
    {
        // How long the last frame handed over may take to reach the screen, and the thread of an OpenGL context to end.
        private static readonly TimeSpan LastFrameLimit = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan ContextEndLimit = TimeSpan.FromSeconds(2);

        private static readonly TimeSpan UsualHideLimit = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan UsualClosingLimit = TimeSpan.FromMinutes(2);

        /// <summary>
        /// How long a game that begins to close can still run, by the limits of its steps: drawing stops, the last frame arrives, the
        /// window goes from view, and then all the rest, whether the window went or not (<see cref="HideWithin"/>).
        /// </summary>
        internal static readonly TimeSpan LongestClosing =
            TimeSpan.FromMilliseconds(GameThread.StopTimeoutMs) + LastFrameLimit + UsualHideLimit + UsualClosingLimit;

        /// <summary>
        /// The wishes of other starts to see this game's window. The thread that owns the window grants them, and closing answers
        /// that the game is about to end.
        /// </summary>
        internal ShowRequests ShowRequests { get; init; } = new();

        /// <summary>Brings the window to the front, on the thread that owns it.</summary>
        internal Action<Sdl2Window> ShowWindow { get; init; } = DesktopWindow.BringToFront;

        /// <summary>
        /// Ends the process, from any thread, after whatever has to follow the game. Closing calls it when a wait in it does
        /// not come back. Null where the process outlives the game, and closing then waits.
        /// </summary>
        internal Action? EndStuckProcess { get; set; }

        /// <summary>
        /// How long all of closing may take. It is longer than the limited waits inside closing add up to, so it ends only a
        /// wait that has no limit of its own, such as the one for the last database writes.
        /// </summary>
        internal TimeSpan ClosingLimit { get; set; } = UsualClosingLimit;

        /// <summary>How long the window system may take to hide the window.</summary>
        internal TimeSpan HideLimit { get; set; } = UsualHideLimit;

        /// <summary>How long the graphics device and the window may take to go.</summary>
        internal TimeSpan GraphicsLimit { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>Whether closing left the window, and perhaps the graphics device, to the end of the process: a thread still used them.</summary>
        internal bool GraphicsLeftBehind { get; private set; }

        private ExitDeadline? Deadline(TimeSpan limit, string waitingFor) =>
            EndStuckProcess is { } end ? new ExitDeadline(limit, waitingFor, end) : null;

        // The window goes from view as soon as nothing more is drawn into it, before the game saves. A frame the draw thread has
        // handed over may still be on its way to the screen, and a swap to a hidden window can wait for ever on Wayland, so the
        // device finishes first. A device that does not answer leaves the window in view, and Dispose deals with it.
        private void HideWindowOnceDrawn()
        {
            if (threadRunner.DrawThread.IsAbandoned || !window.Exists) return;
            if (!Task.Run(graphicsDevice.WaitForIdle).Wait(LastFrameLimit)) return;
            HideWithin(() => window.Visible = false);
        }

        /// <summary>
        /// Runs <paramref name="hide"/>, which asks the window system to take the window from view. That may never return, and
        /// nothing is saved yet: past <see cref="HideLimit"/>, another thread saves what closing saves and ends the process.
        /// </summary>
        internal void HideWithin(Action hide)
        {
            using var hiding = EndStuckProcess is { } end
                ? new ExitDeadline(HideLimit, "the window to go from view", () =>
                {
                    using (Deadline(ClosingLimit, "the game to save")) SaveForClosing();
                    end();
                })
                : null;
            hide();
        }

        // A draw thread that did not stop is inside a frame: any wait for the device can last as long as the frame does, and
        // releasing what it draws with can crash the driver. The end of the process takes all of it.
        private bool LeaveGraphicsToTheProcessEnd()
        {
            if (threadRunner?.DrawThread.IsAbandoned != true) return false;
            GraphicsLeftBehind = true;
            Console.WriteLine("[ERROR] ERR_GRAPHICS_ABANDONED: drawing did not stop; the graphics device and the window are left to the end of the process");
            return true;
        }

        /// <summary>Whether closing left the sound output and all sounds to the end of the process: a driver was still opening it.</summary>
        internal bool SoundLeftBehind { get; private set; }

        // Freeing a track, or waiting for a worker that loads one, can last as long as the driver that is opening an output.
        private bool LeaveSoundToTheProcessEnd()
        {
            if (audioManager?.IsOpeningOutput != true) return false;
            SoundLeftBehind = true;
            Console.WriteLine("[INFO] a sound output was still being opened; the sounds are left to the end of the process");
            return true;
        }

        // A driver can stop answering with drawing already stopped, and then the device's wait for it never returns.
        private void ReleaseGraphics()
        {
            using var releasing = Deadline(GraphicsLimit, "the graphics device and the window");
            renderer?.Dispose();
            // An OpenGL device only queues the end of its context: its own thread lets go of the window after Dispose returns.
            Thread? contextThread = graphicsDevice is null ? null : ContextThread(graphicsDevice);
            graphicsDevice?.Dispose();
            if (contextThread?.Join(ContextEndLimit) == false)
            {
                GraphicsLeftBehind = true;
                Console.WriteLine("[WARN] ERR_GRAPHICS_CONTEXT_LEFT: the OpenGL context did not end; the window is left to the end of the process");
                return;
            }
            DesktopWindow.Destroy(window);
        }

        // The thread that holds the context of an OpenGL device; null for a device of another kind.
        private static Thread? ContextThread(GraphicsDevice device)
        {
            if (!device.GetOpenGLInfo(out var gl)) return null;
            Thread? holder = null;
            gl.ExecuteOnGLThread(() => holder = Thread.CurrentThread);
            return holder;
        }
    }
}
