using System;
using OpenRT.Configuration;

namespace OpenRT.Threading
{
    public class ThreadRunner : IDisposable
    {
        public UpdateThread UpdateThread { get; }
        public AudioThread AudioThread { get; }
        public DrawThread DrawThread { get; }

        public ExecutionMode Mode { get; private set; } = ExecutionMode.MultiThreaded;

        public ThreadRunner(Action<double> onUpdate, Action<double> onAudio, Action<double> onDraw)
        {
            UpdateThread = new UpdateThread(onUpdate, 1000.0);
            AudioThread = new AudioThread(onAudio, 60.0);
            DrawThread = new DrawThread(onDraw, 240.0);
        }

        public void Start(ExecutionMode mode = ExecutionMode.MultiThreaded)
        {
            SetExecutionMode(mode);
        }

        public void SetExecutionMode(ExecutionMode mode)
        {
            Mode = mode;
            if (mode == ExecutionMode.MultiThreaded)
            {
                UpdateThread.Start();
                AudioThread.Start();
                DrawThread.Start();
            }
            else
            {
                UpdateThread.Stop();
                AudioThread.Stop();
                DrawThread.Stop();
            }
        }

        public void SingleThreadUpdate(double elapsedMs)
        {
            if (Mode == ExecutionMode.SingleThreaded)
            {
                UpdateThread.SingleThreadTick(elapsedMs);
                AudioThread.SingleThreadTick(elapsedMs);
            }
        }

        public void Dispose()
        {
            // The draw thread stops first: it must not render while the graphics device is disposed.
            DrawThread.Stop();
            UpdateThread.Stop();
            AudioThread.Stop();
        }
    }
}
