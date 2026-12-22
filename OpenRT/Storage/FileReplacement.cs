using System;
using System.IO;
using System.Threading;

namespace OpenRT.Storage
{
    /// <summary>
    /// Moves a finished temporary file to its place. On Windows the move fails while another program has either file open, as a
    /// virus scanner does for a moment with every new file, so there it is tried again for about a fifth of a second.
    /// </summary>
    public static class FileReplacement
    {
        private const int WindowsAttempts = 12;
        private const int FirstDelayMs = 2;
        private const int LongestDelayMs = 25;

        /// <summary>
        /// Moves <paramref name="source"/> to <paramref name="target"/>, like <see cref="File.Move(string, string, bool)"/>, whose
        /// exceptions it throws once no attempt is left or waiting cannot help. Blocks while it waits.
        /// </summary>
        public static void Move(string source, string target, bool overwrite) =>
            Move(source, target, overwrite, OperatingSystem.IsWindows() ? WindowsAttempts : 1, File.Move, Thread.Sleep);

        /// <summary>The move with its attempts, file operation and wait given, for tests.</summary>
        public static void Move(string source, string target, bool overwrite, int attempts, Action<string, string, bool> move, Action<int> wait)
        {
            int delayMs = FirstDelayMs;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    move(source, target, overwrite);
                    return;
                }
                catch (Exception ex) when (attempt < attempts
                    && ex is IOException or UnauthorizedAccessException
                    && WaitingCanHelp(source, target, overwrite))
                {
                    wait(delayMs);
                    delayMs = Math.Min(delayMs * 2, LongestDelayMs);
                }
            }
        }

        // A missing source, a folder in the way or a taken name stays as it is however long the move waits.
        private static bool WaitingCanHelp(string source, string target, bool overwrite) =>
            File.Exists(source) && !Directory.Exists(target) && (overwrite || !File.Exists(target));
    }
}
