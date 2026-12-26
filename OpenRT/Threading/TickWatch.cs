using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Text;

namespace OpenRT.Threading
{
    /// <summary>
    /// What the graphics driver has been given to make, counted from the start: textures, their bytes, and fragment shaders
    /// drawn with for the first time. Under OpenGL the driver does that work while the frame is presented.
    /// </summary>
    internal readonly record struct DriverWork(long Textures, long TextureBytes, long Shaders);

    /// <summary>
    /// Times the ticks of one thread and writes a line when one takes far longer than it may: how long, which steps of the
    /// tick the time went to, and what was on screen. At most one line a second. A tick within the limit costs a read of the
    /// clock for each step and one of the garbage collector's pause time, and nothing is allocated. Use it from its thread
    /// only.
    /// </summary>
    public sealed class TickWatch
    {
        /// <summary>
        /// The longest a tick may take in the game. A response within 100 ms still feels immediate; the update thread ticks
        /// every millisecond and a frame takes under 17, so a tick past this is a stall the player notices.
        /// </summary>
        public const double LimitMs = 100.0;

        private const double QuietMs = 1000.0;

        // More than any tick names; the time of a step past these counts into the last.
        private const int MostSteps = 16;

        // A step that took less is left out of the line.
        private const double LeastNamedMs = 1.0;

        // The watch whose tick this thread is in, for parts named from deep inside one.
        [ThreadStatic]
        private static TickWatch? onThread;

        private readonly string thread;
        private readonly double limitMs;
        private readonly Func<string> screen;
        private readonly Action<string> write;
        private readonly Func<long> now;
        private readonly long ticksPerSecond;

        private readonly string[] names = new string[MostSteps];
        private readonly long[] times = new long[MostSteps];
        private int count;
        private long begun, stepBegun, waited;
        private string step = "";
        private bool waiting;
        private TimeSpan pausesBefore, compiledBefore;
        // Read at this tick's start and at the one before: work queued between two ticks is done in the later one.
        private DriverWork workBefore, workAtStart;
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
            count = 0;
            waited = 0;
            step = "tick";
            waiting = false;
            pausesBefore = GC.GetTotalPauseDuration();
            compiledBefore = JitInfo.GetCompilationTime(currentThread: true);
            if (Work != null)
            {
                workBefore = workAtStart;
                workAtStart = Work();
            }
            onThread = this;
        }

        /// <summary>What the tick does from here on. Pass a constant, so that naming a step allocates nothing.</summary>
        public void Step(string name) => Next(name, waits: false);

        /// <summary>
        /// Counts what the graphics driver was given to make, for the line of a slow tick; null for a thread that draws
        /// nothing. Read at the start of every tick, so it must allocate nothing.
        /// </summary>
        internal Func<DriverWork>? Work { get; init; }

        /// <summary>
        /// Names a part of the running tick from inside what the tick calls, until disposed, when the step before goes on.
        /// Does nothing on a thread that is not in a watched tick.
        /// </summary>
        public static Part Within(string name) => new(onThread, name);

        /// <summary>A step that waits for the screen, which does not count against the limit.</summary>
        public void Wait(string name) => Next(name, waits: true);

        private void Next(string name, bool waits)
        {
            long time = now();
            long took = time - stepBegun;
            if (waiting) waited += took;
            else Add(step, took);
            step = name;
            stepBegun = time;
            waiting = waits;
        }

        // A step named again, as by two parts of a tick that do the same, adds to its time.
        private void Add(string name, long took)
        {
            int i = 0;
            while (i < count && !ReferenceEquals(names[i], name)) i++;
            if (i == count)
            {
                if (count == MostSteps) i = MostSteps - 1;
                else
                {
                    names[i] = name;
                    times[i] = 0;
                    count++;
                }
            }
            times[i] += took;
        }

        public void End()
        {
            onThread = null;
            Next("", waits: false);
            double took = Milliseconds(stepBegun - begun - waited);
            if (took <= limitMs || (written && Milliseconds(stepBegun - writtenAt) < QuietMs)) return;
            written = true;
            writtenAt = stepBegun;
            double paused = (GC.GetTotalPauseDuration() - pausesBefore).TotalMilliseconds;
            int longest = 0;
            for (int i = 1; i < count; i++)
            {
                if (times[i] > times[longest]) longest = i;
            }
            var others = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                if (i == longest || Milliseconds(times[i]) < LeastNamedMs) continue;
                others.Append(others.Length == 0 ? "; also: " : ", ")
                    .Append(CultureInfo.InvariantCulture, $"{names[i]} {Milliseconds(times[i]):F0} ms");
            }
            double compiled = (JitInfo.GetCompilationTime(currentThread: true) - compiledBefore).TotalMilliseconds;
            var extra = new StringBuilder();
            if (compiled >= LeastNamedMs) extra.Append(CultureInfo.InvariantCulture, $"; compiling code: {compiled:F0} ms");
            if (Work != null)
            {
                var made = Work();
                if (made.Textures > workBefore.Textures)
                    extra.Append(CultureInfo.InvariantCulture,
                        $"; new textures: {made.Textures - workBefore.Textures} ({(made.TextureBytes - workBefore.TextureBytes) / 1048576.0:F1} MB)");
                if (made.Shaders > workBefore.Shaders)
                    extra.Append(CultureInfo.InvariantCulture, $"; shaders drawn for the first time: {made.Shaders - workBefore.Shaders}");
            }
            write(string.Create(CultureInfo.InvariantCulture,
                $"[WARN] ERR_TICK_SLOW: {DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} the {thread} thread took {took:F0} ms for one tick (limit {limitMs:F0} ms); longest step: {names[longest]}, {Milliseconds(times[longest]):F0} ms{others}; garbage collection: {paused:F0} ms{extra}; screen: {screen()}"));
        }

        /// <summary>A part of a tick named by <see cref="Within"/>.</summary>
        public readonly struct Part : IDisposable
        {
            private readonly TickWatch? watch;
            private readonly string before;
            private readonly bool waited;

            internal Part(TickWatch? watch, string name)
            {
                this.watch = watch;
                before = watch?.step ?? "";
                waited = watch?.waiting ?? false;
                watch?.Step(name);
            }

            public void Dispose() => watch?.Next(before, waited);
        }

        private double Milliseconds(long ticks) => ticks * 1000.0 / ticksPerSecond;
    }
}
