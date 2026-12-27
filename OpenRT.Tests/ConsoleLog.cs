namespace OpenRT.Tests
{
    /// <summary>
    /// What code writes to the console, which is what the game's log holds. A test that uses it is marked
    /// <c>NonParallelizable</c>, because the console belongs to the whole run.
    /// </summary>
    internal static class ConsoleLog
    {
        /// <summary>The lines <paramref name="run"/> writes that contain <paramref name="part"/>.</summary>
        public static string[] LinesWith(string part, Action run)
        {
            var written = new StringWriter();
            TextWriter console = Console.Out;
            Console.SetOut(TextWriter.Synchronized(written));
            try
            {
                run();
            }
            finally
            {
                Console.SetOut(console);
            }
            return written.ToString().Split(Environment.NewLine).Where(line => line.Contains(part)).ToArray();
        }
    }
}
