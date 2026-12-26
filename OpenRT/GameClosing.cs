using System;
using OpenRT.Graphics;
using OpenRT.Threading;

namespace OpenRT
{
    // The end of the graphics: drawing stops, then the device goes, and the window goes last. No step of it, and nothing else
    // in closing, may keep a game that was closed running.
    public partial class Game
    {
        /// <summary>
        /// Ends the process, from any thread, after whatever has to follow the game. Closing calls it when a wait in it does
        /// not come back. Null where the process outlives the game, and closing then waits.
        /// </summary>
        internal Action? EndStuckProcess { get; set; }

        /// <summary>
        /// How long all of closing may take. It is longer than the limited waits inside closing add up to, so it ends only a
        /// wait that has no limit of its own, such as the one for the last database writes.
        /// </summary>
        internal TimeSpan ClosingLimit { get; set; } = TimeSpan.FromMinutes(2);

        /// <summary>How long the graphics device and the window may take to go.</summary>
        internal TimeSpan GraphicsLimit { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>Whether closing left the graphics device and the window as they were, because the draw thread still ran.</summary>
        internal bool GraphicsLeftBehind { get; private set; }

        private ExitDeadline? Deadline(TimeSpan limit, string waitingFor) =>
            EndStuckProcess is { } end ? new ExitDeadline(limit, waitingFor, end) : null;

        // A draw thread that did not stop is inside a frame: any wait for the device can last as long as the frame does, and
        // releasing what it draws with can crash the driver. The end of the process takes all of it.
        private bool LeaveGraphicsToTheProcessEnd()
        {
            if (threadRunner?.DrawThread.IsAbandoned != true) return false;
            GraphicsLeftBehind = true;
            Console.WriteLine("[ERROR] ERR_GRAPHICS_ABANDONED: drawing did not stop; the graphics device and the window are left to the end of the process");
            return true;
        }

        // A driver can stop answering with drawing already stopped, and then the device's wait for it never returns.
        private void ReleaseGraphics()
        {
            using var releasing = Deadline(GraphicsLimit, "the graphics device and the window");
            renderer?.Dispose();
            graphicsDevice?.Dispose();
            DesktopWindow.Destroy(window);
        }
    }
}
