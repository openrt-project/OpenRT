using System;
using System.Diagnostics;
using System.Threading;

namespace OpenRT.Threading
{
    public abstract class GameThread
    {
        public string Name { get; }
        public double TargetHz { get; set; }
        public bool IsRunning { get; private set; }
        public bool IsActive => thread?.IsAlive ?? false;

        public double CurrentHz { get; private set; }
        public double FrameTimeMs { get; private set; }

        internal const int StopTimeoutMs = 2000;

        /// <summary>Told of each tick, to say in the log which took far too long; null watches nothing.</summary>
        public TickWatch? Watch { get; set; }

        private Thread? thread;
        // The last thread Stop gave up waiting for.
        private Thread? abandoned;

        /// <summary>Whether a thread that <see cref="Stop"/> gave up on still runs, and so may still use what its ticks use.</summary>
        public bool IsAbandoned => abandoned?.IsAlive == true;
        private CancellationTokenSource cts = new();
        private readonly Stopwatch frameStopwatch = new();
        private readonly Stopwatch hzStopwatch = new();
        private int frameCount = 0;

        protected GameThread(string name, double targetHz = 1000.0)
        {
            Name = name;
            TargetHz = targetHz;
        }

        public void Start()
        {
            if (IsRunning) return;
            IsRunning = true;

            // A cancelled source stays cancelled; a restarted thread needs a fresh one.
            cts = new CancellationTokenSource();
            var token = cts.Token;
            thread = new Thread(() => RunLoop(token))
            {
                Name = Name,
                IsBackground = true
            };
            thread.Start();
        }

        public void Stop()
        {
            IsRunning = false;
            cts.Cancel();
            // A thread asked to stop from its own tick (a settings change) exits after that tick;
            // joining itself would only wait out the timeout.
            if (thread != null && thread != Thread.CurrentThread && !thread.Join(StopTimeoutMs))
            {
                abandoned = thread;
                Console.WriteLine($"[WARN] ERR_THREAD_STOP_TIMEOUT: {Name} did not stop within {StopTimeoutMs} ms");
            }
            thread = null;
        }

        private void RunLoop(CancellationToken token)
        {
            hzStopwatch.Start();
            frameStopwatch.Start();
            double elapsedMs = TargetHz > 0 ? 1000.0 / TargetHz : 1.0;
            using var wait = new PreciseWait();
            var schedule = new FrameSchedule(Stopwatch.Frequency, Stopwatch.GetTimestamp());

            while (IsRunning && !token.IsCancellationRequested)
            {
                long startTicks = Stopwatch.GetTimestamp();

                // Execute thread frame payload
                var watch = Watch;
                watch?.Begin();
                OnTick(elapsedMs);
                watch?.End();

                frameCount++;
                if (hzStopwatch.ElapsedMilliseconds >= 250)
                {
                    CurrentHz = (frameCount * 1000.0) / hzStopwatch.ElapsedMilliseconds;
                    frameCount = 0;
                    hzStopwatch.Restart();
                }

                // Returns at once when the rate is not limited: the deadline is then the present.
                wait.Until(schedule.Next(Stopwatch.GetTimestamp(), TargetHz), token);

                long endTicks = Stopwatch.GetTimestamp();
                elapsedMs = (endTicks - startTicks) * 1000.0 / Stopwatch.Frequency;
                FrameTimeMs = FrameTimeMs * 0.9 + elapsedMs * 0.1;
            }
        }

        protected abstract void OnTick(double elapsedMs);
    }
}
