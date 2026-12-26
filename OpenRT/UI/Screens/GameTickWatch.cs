using System;
using OpenRT.Threading;

namespace OpenRT
{
    // The game's side of the watch that writes a line when a tick of the update or draw thread takes far too long.
    public partial class Game
    {
        // Null without running threads, as in tests that step the game themselves, and in a visual snapshot run, which
        // does its slow work inside the ticks on purpose.
        private TickWatch? updateWatch;

        private void WatchTicks()
        {
            if (snapshotDirectory != null) return;
            string Screen() => currentScreen.ToString();
            threadRunner.UpdateThread.Watch = updateWatch = new TickWatch("update", Screen, Console.WriteLine);
            threadRunner.DrawThread.Watch = new TickWatch("draw", Screen, Console.WriteLine);
        }
    }
}
