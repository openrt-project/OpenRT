using System.Collections.Concurrent;
using System.Diagnostics;
using OpenRT.UI.Kit;

namespace OpenRT.Graphics.Fonts
{
    /// <summary>
    /// Rasterises lines of text on background threads for a screen that draws every frame. The draw thread asks for a line on
    /// every frame it wants it drawn (<see cref="Request"/>); a line that was not asked for in the previous frame has scrolled
    /// away and is dropped before any worker starts it, so a fast scroll costs nothing for the rows it passes. Finished lines
    /// wait for the draw thread, which turns a few of them into textures at the start of each frame (<see cref="Upload"/>)
    /// within the frame's upload budget. Nothing here ever makes the draw thread wait for a worker. Both queues are bounded.
    /// A line that fails to rasterise is remembered and left undrawn, and the failure is logged once.
    /// </summary>
    public sealed class TextRasterWorkers : IDisposable
    {
        public const int DefaultThreads = 2;

        /// <summary>A screen holds a few hundred distinct lines at once; beyond this a new request waits for a later frame.</summary>
        public const int DefaultMaxPending = 512;

        /// <summary>Finished lines waiting for their upload; workers pause beyond this so a long scroll does not pile up pixels.</summary>
        public const int DefaultMaxReady = 64;

        // Failed lines are remembered so that they are not tried every frame; a full memory is emptied, which at worst
        // retries (and logs) an old failure once more.
        private const int FailedMemory = 256;
        private const int DescribedTextLength = 48;

        private readonly record struct ReadyLine(string Key, RasterisedLine Line);

        private readonly Func<TextJob, RasterisedLine> rasterise;
        private readonly Action<string> log;
        private readonly int threadCount;
        private readonly int maxReady;
        private readonly ArtLoadQueue<string, TextJob> queue;
        private readonly ConcurrentQueue<ReadyLine> ready = new();
        private readonly HashSet<string> failed = new();
        private readonly object failedSync = new();
        private readonly SemaphoreSlim wake = new(0);
        private readonly List<Thread> threads = new();
        private readonly object threadSync = new();
        private volatile bool disposed;

        /// <param name="rasterise">Draws one line; called on worker threads, so it must be thread-safe.</param>
        /// <param name="log">Where error lines go; the console by default.</param>
        public TextRasterWorkers(Func<TextJob, RasterisedLine> rasterise, int threadCount = DefaultThreads, int maxPending = DefaultMaxPending, int maxReady = DefaultMaxReady, Action<string>? log = null)
        {
            this.rasterise = rasterise;
            this.threadCount = threadCount;
            this.maxReady = maxReady;
            this.log = log ?? Console.WriteLine;
            queue = new ArtLoadQueue<string, TextJob>(maxEntries: maxPending);
        }

        /// <summary>Lines requested or being drawn, and lines drawn but not yet uploaded.</summary>
        public int Pending => queue.Count;

        /// <summary>Finished lines waiting for <see cref="Upload"/>.</summary>
        public int ReadyCount => ready.Count;

        /// <summary>Whether <paramref name="key"/> failed to rasterise and is left undrawn.</summary>
        public bool HasFailed(string key)
        {
            lock (failedSync) return failed.Contains(key);
        }

        /// <summary>Starts a frame (draw thread): lines that the previous frame did not ask for are dropped.</summary>
        public void BeginFrame() => queue.BeginFrame();

        /// <summary>
        /// Asks for <paramref name="job"/> to be prepared, under <paramref name="key"/> (<see cref="TextJob.Key"/>). Asking again keeps the
        /// request alive and does not queue it twice. Workers take the highest <paramref name="rank"/> first, and among equals the
        /// newest request. Returns false when nothing is pending for the line: it failed before, or the queue is full and the
        /// line has to be asked for again on a later frame.
        /// </summary>
        public bool Request(string key, TextJob job, int rank = 0)
        {
            if (disposed || HasFailed(key)) return false;
            // Only a new request wakes a worker; a pending one is repeated every frame.
            bool isNew = !queue.Contains(key);
            if (!queue.Want(key, job, NowMs(), priority: rank)) return false;
            if (isNew)
            {
                EnsureThreads();
                wake.Release();
            }
            return true;
        }

        /// <summary>
        /// Hands the finished lines to <paramref name="accept"/>, with the key they were requested under (draw thread): at most
        /// <paramref name="limit"/> of them, and only while <paramref name="budget"/> allows the pixels. A line whose
        /// <paramref name="accept"/> throws is logged and left undrawn. Returns how many lines were handed over.
        /// </summary>
        public int Upload(UploadBudget budget, int limit, Action<string, RasterisedLine> accept)
        {
            int handed = 0;
            while (handed < limit && ready.TryPeek(out var next))
            {
                if (!budget.TryClaim(next.Line.PixelCount)) break;
                // The draw thread is the only consumer until Dispose, which empties the queue from its own thread: a line lost to
                // that race is dropped with the rest, and the line dequeued here is the one that was peeked otherwise.
                if (!ready.TryDequeue(out next)) break;
                try
                {
                    accept(next.Key, next.Line);
                }
                catch (Exception ex)
                {
                    ReportFailure(next.Key, "ERR_UI_TEXT_UPLOAD_FAILED", ex);
                }
                finally
                {
                    queue.Complete(next.Key);
                }
                handed++;
            }

            // Workers that paused with the ready queue full resume without waiting out their poll.
            if (handed > 0) wake.Release();
            return handed;
        }

        private void EnsureThreads()
        {
            lock (threadSync)
            {
                if (threads.Count > 0 || disposed) return;
                for (int i = 0; i < threadCount; i++)
                {
                    var thread = new Thread(WorkLoop) { Name = $"OpenRT text rasteriser {i + 1}", IsBackground = true, Priority = ThreadPriority.BelowNormal };
                    threads.Add(thread);
                    thread.Start();
                }
            }
        }

        private void WorkLoop()
        {
            while (!disposed)
            {
                if (ready.Count >= maxReady || !queue.TryTake(NowMs(), out var key, out var job))
                {
                    wake.Wait(20);
                    continue;
                }

                // A request can be queued again between the failed check in Request and the failing worker's Complete; it is not tried twice.
                if (HasFailed(key))
                {
                    queue.Complete(key);
                    continue;
                }

                RasterisedLine line;
                try
                {
                    line = rasterise(job);
                }
                catch (Exception ex)
                {
                    // A fault in the font library must not end the worker. The line stays undrawn and is not asked for again.
                    ReportFailure(key, "ERR_UI_TEXT_RASTER_FAILED", ex);
                    queue.Complete(key);
                    continue;
                }

                ready.Enqueue(new ReadyLine(key, line));
                // A worker still drawing when Dispose gave up waiting for it enqueues after Dispose emptied the queue. Dispose
                // sets the flag before it empties, so either this check sees the flag or Dispose's pass sees the line.
                if (disposed) DrainReady();
            }
        }

        /// <summary>
        /// Records that the line requested under <paramref name="key"/> cannot be made, so it is left undrawn and never asked for
        /// again, and logs <paramref name="code"/> with the cause once. The draw thread reports a line it failed to make in its own
        /// call the same way. Thread-safe.
        /// </summary>
        public void ReportFailure(string key, string code, Exception ex)
        {
            bool first;
            lock (failedSync)
            {
                if (failed.Count >= FailedMemory) failed.Clear();
                first = failed.Add(key);
            }
            if (first) log($"[ERROR] {code}: {Describe(key)}: {ex.Message}");
        }

        private void DrainReady()
        {
            while (ready.TryDequeue(out _)) { }
        }

        // The key starts with the text, so a log line names the line without carrying a whole title.
        private static string Describe(string key)
        {
            int end = key.IndexOf('\u0001');
            string text = end < 0 ? key : key[..end];
            return text.Length > DescribedTextLength ? $"\"{text[..DescribedTextLength]}...\"" : $"\"{text}\"";
        }

        private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        public void Dispose()
        {
            disposed = true;
            wake.Release(threadCount);
            List<Thread> running;
            lock (threadSync) running = new List<Thread>(threads);
            foreach (var thread in running) thread.Join(2000);
            DrainReady();
            queue.Clear();
        }
    }
}
