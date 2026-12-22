using System;
using System.Diagnostics;
using OpenRT.Framework.Graphics;

namespace OpenRT.Timing
{
    public class StopwatchClock : IClock
    {
        private readonly Stopwatch stopwatch = new();
        private double seekOffset = 0;

        public double CurrentTime => seekOffset + stopwatch.Elapsed.TotalMilliseconds * Rate;
        public double Rate { get; set; } = 1.0;
        public bool IsRunning => stopwatch.IsRunning;

        public StopwatchClock(bool start = false)
        {
            if (start) Start();
        }

        public void Start() => stopwatch.Start();
        public void Stop() => stopwatch.Stop();
        public void Reset()
        {
            stopwatch.Reset();
            seekOffset = 0;
        }

        public void Seek(double timeMs)
        {
            seekOffset = timeMs;
            stopwatch.Restart();
        }
    }

    public class FramedClock : IFrameBasedClock
    {
        public IClock Source { get; private set; }

        public double CurrentTime { get; protected set; }
        protected double LastFrameTime { get; set; }
        public double ElapsedFrameTime => CurrentTime - LastFrameTime;
        public double Rate => Source.Rate;
        public bool IsRunning => Source.IsRunning;

        public FramedClock(IClock? source = null)
        {
            Source = source ?? new StopwatchClock(true);
            CurrentTime = Source.CurrentTime;
            LastFrameTime = CurrentTime;
        }

        public void ChangeSource(IClock source)
        {
            Source = source;
            CurrentTime = source.CurrentTime;
            LastFrameTime = CurrentTime;
        }

        public virtual void ProcessFrame()
        {
            LastFrameTime = CurrentTime;
            CurrentTime = Source.CurrentTime;
        }
    }

    public class InterpolatingFramedClock : IFrameBasedClock
    {
        public double AllowableErrorMilliseconds { get; set; } = 1000.0 / 60.0 * 2.0; // 33.3ms
        public double DriftRecoveryHalfLife { get; set; } = 50.0; // 50ms

        public bool IsInterpolating { get; private set; }
        public double Drift => CurrentTime - framedSourceClock.CurrentTime;
        public double Rate => framedSourceClock.Rate;
        public bool IsRunning { get; private set; }
        public double ElapsedFrameTime { get; private set; }
        public double CurrentTime { get; private set; }

        public IClock Source { get; private set; }
        private IFrameBasedClock framedSourceClock;
        private readonly FramedClock realtimeClock = new(new StopwatchClock(true));

        private double currentTime;

        public InterpolatingFramedClock(IClock? source = null)
        {
            Source = source ?? new StopwatchClock(true);
            framedSourceClock = Source as IFrameBasedClock ?? new FramedClock(Source);
            currentTime = framedSourceClock.CurrentTime;
            CurrentTime = currentTime;
        }

        public void ChangeSource(IClock? source)
        {
            Source = source ?? new StopwatchClock(true);
            framedSourceClock = Source as IFrameBasedClock ?? new FramedClock(Source);
            IsInterpolating = false;
            currentTime = framedSourceClock.CurrentTime;
            CurrentTime = currentTime;
        }

        public void ProcessFrame()
        {
            double lastTime = currentTime;

            realtimeClock.ProcessFrame();
            framedSourceClock.ProcessFrame();

            bool sourceIsRunning = framedSourceClock.IsRunning;
            bool sourceHasElapsed = framedSourceClock.ElapsedFrameTime != 0;

            try
            {
                if (!sourceIsRunning)
                {
                    if (sourceHasElapsed)
                    {
                        IsInterpolating = false;
                        currentTime = framedSourceClock.CurrentTime;
                    }
                    return;
                }

                if (IsInterpolating)
                {
                    currentTime += realtimeClock.ElapsedFrameTime * Rate;

                    // Continuous damping towards ground truth
                    currentTime = Interpolation.DampContinuously(currentTime, framedSourceClock.CurrentTime, DriftRecoveryHalfLife, realtimeClock.ElapsedFrameTime);

                    bool withinAllowableError = Math.Abs(framedSourceClock.CurrentTime - currentTime) <= AllowableErrorMilliseconds * Math.Max(1.0, Rate);
                    if (!withinAllowableError)
                    {
                        IsInterpolating = false;
                        currentTime = framedSourceClock.CurrentTime;
                    }
                }
                else
                {
                    currentTime = framedSourceClock.CurrentTime;
                    if (sourceHasElapsed)
                        IsInterpolating = true;
                }

                // Monotonic progression unless seeking backward
                bool elapsedInOpposingDirection = framedSourceClock.ElapsedFrameTime != 0 && Math.Sign(framedSourceClock.ElapsedFrameTime) != Math.Sign(Rate);
                if (!elapsedInOpposingDirection)
                    currentTime = Rate >= 0 ? Math.Max(lastTime, currentTime) : Math.Min(lastTime, currentTime);
            }
            finally
            {
                IsRunning = sourceIsRunning;
                CurrentTime = currentTime;
                ElapsedFrameTime = currentTime - lastTime;
            }
        }
    }
}
