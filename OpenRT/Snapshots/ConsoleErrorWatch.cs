using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenRT.Snapshots
{
    /// <summary>
    /// Passes everything written to the console on and remembers the lines that carry an <c>ERR_*</c> code, so a snapshot run can
    /// fail on a logged error nobody was watching the log for. Safe to write to from any thread.
    /// </summary>
    public sealed class ConsoleErrorWatch : TextWriter
    {
        private const int MaxRemembered = 500;
        private static readonly Regex Code = new(@"ERR_[A-Z0-9_]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly TextWriter inner;
        private readonly object sync = new();
        private readonly StringBuilder line = new();
        private readonly List<string> errorLines = new();

        public ConsoleErrorWatch(TextWriter inner)
        {
            this.inner = inner;
        }

        public override Encoding Encoding => inner.Encoding;

        /// <summary>Replaces the console's output with a watch over it and returns the watch.</summary>
        public static ConsoleErrorWatch Install()
        {
            var watch = new ConsoleErrorWatch(Console.Out);
            Console.SetOut(watch);
            return watch;
        }

        /// <summary>The complete lines written so far that carry an <c>ERR_*</c> code (at most the first 500).</summary>
        public IReadOnlyList<string> ErrorLines()
        {
            lock (sync) return errorLines.ToList();
        }

        /// <summary>The lines whose first <c>ERR_*</c> code <paramref name="rules"/> does not allow.</summary>
        public IReadOnlyList<string> UnexpectedLines(SnapshotRules rules) =>
            ErrorLines().Where(text => !rules.IsErrorCodeAllowed(Code.Match(text).Value)).ToList();

        public override void Write(char value)
        {
            lock (sync)
            {
                inner.Write(value);
                Track(value);
            }
        }

        public override void Write(string? value)
        {
            if (value == null) return;
            lock (sync)
            {
                inner.Write(value);
                foreach (char c in value) Track(c);
            }
        }

        public override void Write(char[] buffer, int index, int count)
        {
            lock (sync)
            {
                inner.Write(buffer, index, count);
                for (int i = index; i < index + count; i++) Track(buffer[i]);
            }
        }

        public override void Flush()
        {
            lock (sync) inner.Flush();
        }

        private void Track(char c)
        {
            if (c != '\n')
            {
                if (c != '\r') line.Append(c);
                return;
            }
            string text = line.ToString();
            line.Clear();
            if (errorLines.Count < MaxRemembered && Code.IsMatch(text)) errorLines.Add(text);
        }
    }
}
