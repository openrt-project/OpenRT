using System;
using System.Diagnostics;

namespace OpenRT.Framework.Timing
{
    public interface IClock
    {
        double CurrentTime { get; }
        double ElapsedFrameTime { get; }
        double FramesPerSecond { get; }
        bool IsRunning { get; }
    }

    public class FrameClock : IClock
    {
        private readonly Stopwatch stopwatch = new();
        private double lastTime;
        private double framesPerSecond;
        private int frameCount;
        private double fpsTimer;

        public double CurrentTime { get; private set; }
        public double ElapsedFrameTime { get; private set; }
        public double FramesPerSecond => framesPerSecond;
        public bool IsRunning => stopwatch.IsRunning;

        public FrameClock()
        {
            stopwatch.Start();
        }

        public void ProcessFrame()
        {
            double now = stopwatch.Elapsed.TotalMilliseconds;
            ElapsedFrameTime = Math.Clamp(now - lastTime, 0, 100); // Prevent massive delta spikes
            lastTime = now;
            CurrentTime = now;

            frameCount++;
            fpsTimer += ElapsedFrameTime;
            if (fpsTimer >= 1000.0)
            {
                framesPerSecond = (frameCount * 1000.0) / fpsTimer;
                frameCount = 0;
                fpsTimer = 0;
            }
        }

        public void Reset()
        {
            stopwatch.Restart();
            lastTime = 0;
            CurrentTime = 0;
            ElapsedFrameTime = 0;
        }
    }
}
