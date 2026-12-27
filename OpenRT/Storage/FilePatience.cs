using System;
using System.IO;
using System.Threading;

namespace OpenRT.Storage
{
    /// <summary>
    /// The time the game waits for files another program holds for a moment, as a virus scanner, a backup or a sync program
    /// does. All waits of one object share it, so a file that stays held delays the start only once. For one thread at a time.
    /// </summary>
    public sealed class FilePatience
    {
        /// <summary>How long all waits of one object take together, in milliseconds.</summary>
        public const int LimitMs = 2000;

        private const int LongestDelayMs = 250;

        private readonly Action<int> wait;
        private int leftMs = LimitMs;
        private int delayMs = 10;

        /// <param name="wait">Waits for a number of milliseconds, given by tests; sleeps when null.</param>
        public FilePatience(Action<int>? wait = null) => this.wait = wait ?? Thread.Sleep;

        /// <summary>The same with all of its time left.</summary>
        public FilePatience Renewed() => new(wait);

        /// <summary>Waits before the next attempt, longer each time. False, at once, when no time is left.</summary>
        public bool Wait()
        {
            int ms = Math.Min(delayMs, leftMs);
            if (ms == 0) return false;
            leftMs -= ms;
            delayMs = Math.Min(delayMs * 2, LongestDelayMs);
            wait(ms);
            return true;
        }

        /// <summary>The text of the file, or null when there is no such file. A file that is free is read without a wait.</summary>
        /// <exception cref="IOException">The file is there and could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The file is there and could not be read.</exception>
        public string? ReadText(string path)
        {
            while (true)
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (!Wait()) throw;
                }
            }
        }
    }
}
