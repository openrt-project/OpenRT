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

        private const int StopTimeoutMs = 2000;

        private Thread? thread;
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
            if (thread != null && thread != Thread.CurrentThread)
            {
                thread.Join(StopTimeoutMs);
            }
            thread = null;
        }

        private void RunLoop(CancellationToken token)
        {
            hzStopwatch.Start();
            frameStopwatch.Start();
            double elapsedMs = TargetHz > 0 ? 1000.0 / TargetHz : 1.0;
            using var wait = new PreciseWait();
            long due = Stopwatch.GetTimestamp();

            while (IsRunning && !token.IsCancellationRequested)
            {
                long startTicks = Stopwatch.GetTimestamp();

                // Execute thread frame payload
                OnTick(elapsedMs);

                frameCount++;
                if (hzStopwatch.ElapsedMilliseconds >= 250)
                {
                    CurrentHz = (frameCount * 1000.0) / hzStopwatch.ElapsedMilliseconds;
                    frameCount = 0;
                    hzStopwatch.Restart();
                }

                // Each tick is due one period after the one before was due, not after it ended, so the rate holds however long the
                // ticks take. A thread that has fallen a whole period behind starts a new schedule instead of rushing to catch up.
                double targetHz = TargetHz;
                if (targetHz > 0)
                {
                    long period = (long)(Stopwatch.Frequency / targetHz);
                    due += period;
                    long now = Stopwatch.GetTimestamp();
                    if (now - due > period) due = now;
                    wait.Until(due, token);
                }
                else
                {
                    due = Stopwatch.GetTimestamp();
                }

                long endTicks = Stopwatch.GetTimestamp();
                elapsedMs = (endTicks - startTicks) * 1000.0 / Stopwatch.Frequency;
                FrameTimeMs = FrameTimeMs * 0.9 + elapsedMs * 0.1;
            }
        }

        public virtual void SingleThreadTick(double elapsedMs)
        {
            frameCount++;
            if (!hzStopwatch.IsRunning) hzStopwatch.Start();
            if (hzStopwatch.ElapsedMilliseconds >= 250)
            {
                CurrentHz = (frameCount * 1000.0) / hzStopwatch.ElapsedMilliseconds;
                frameCount = 0;
                hzStopwatch.Restart();
            }

            FrameTimeMs = FrameTimeMs * 0.9 + elapsedMs * 0.1;
            OnTick(elapsedMs);
        }

        protected abstract void OnTick(double elapsedMs);
    }
}
