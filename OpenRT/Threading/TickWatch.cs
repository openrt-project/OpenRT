using System;
using System.Diagnostics;
using System.Globalization;

namespace OpenRT.Threading
{
    /// <summary>
    /// Times the ticks of one thread and writes a line when one takes far longer than it may: how long, which step of the
    /// tick took longest, and what was on screen. At most one line a second. A tick within the limit costs two reads of the
    /// clock and one of the garbage collector's pause time, and nothing is allocated. Use it from its thread only.
    /// </summary>
    public sealed class TickWatch
    {
        /// <summary>
        /// The longest a tick may take in the game. A response within 100 ms still feels immediate; the update thread ticks
        /// every millisecond and a frame takes under 17, so a tick past this is a stall the player notices.
        /// </summary>
        public const double LimitMs = 100.0;

        private const double QuietMs = 1000.0;

        private readonly string thread;
        private readonly double limitMs;
        private readonly Func<string> screen;
        private readonly Action<string> write;
        private readonly Func<long> now;
        private readonly long ticksPerSecond;

        private long begun, stepBegun, longest, waited;
        private string step = "", longestStep = "";
        private bool waiting;
        private TimeSpan pausesBefore;
        private long writtenAt;
        private bool written;

        /// <param name="thread">The thread's name in the line.</param>
        /// <param name="screen">What is on screen, asked only when a line is written.</param>
        /// <param name="write">Takes the line.</param>
        /// <param name="limitMs">The longest a tick may take.</param>
        /// <param name="now">The clock in ticks of <paramref name="ticksPerSecond"/>; null reads the high-resolution clock.</param>
        public TickWatch(
            string thread,
            Func<string> screen,
            Action<string> write,
            double limitMs = LimitMs,
            Func<long>? now = null,
            long ticksPerSecond = 0)
        {
            this.thread = thread;
            this.screen = screen;
            this.write = write;
            this.limitMs = limitMs;
            this.now = now ?? Stopwatch.GetTimestamp;
            this.ticksPerSecond = ticksPerSecond > 0 ? ticksPerSecond : Stopwatch.Frequency;
        }

        public void Begin()
        {
            begun = stepBegun = now();
            longest = waited = 0;
            step = longestStep = "tick";
            waiting = false;
            pausesBefore = GC.GetTotalPauseDuration();
        }

        /// <summary>What the tick does from here on. Pass a constant, so that naming a step allocates nothing.</summary>
        public void Step(string name) => Next(name, waits: false);

        /// <summary>A step that waits for the screen, which does not count against the limit.</summary>
        public void Wait(string name) => Next(name, waits: true);

        private void Next(string name, bool waits)
        {
            long time = now();
            long took = time - stepBegun;
            if (waiting) waited += took;
            else if (took > longest)
            {
                longest = took;
                longestStep = step;
            }
            step = name;
            stepBegun = time;
            waiting = waits;
        }

        public void End()
        {
            Next("", waits: false);
            double took = Milliseconds(stepBegun - begun - waited);
            if (took <= limitMs || (written && Milliseconds(stepBegun - writtenAt) < QuietMs)) return;
            written = true;
            writtenAt = stepBegun;
            double paused = (GC.GetTotalPauseDuration() - pausesBefore).TotalMilliseconds;
            write(string.Create(CultureInfo.InvariantCulture,
                $"[WARN] ERR_TICK_SLOW: {DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} the {thread} thread took {took:F0} ms for one tick (limit {limitMs:F0} ms); longest step: {longestStep}, {Milliseconds(longest):F0} ms; garbage collection: {paused:F0} ms; screen: {screen()}"));
        }

        private double Milliseconds(long ticks) => ticks * 1000.0 / ticksPerSecond;
    }
}
