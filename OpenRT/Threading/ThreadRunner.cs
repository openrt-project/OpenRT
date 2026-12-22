using System;

namespace OpenRT.Threading
{
    public class ThreadRunner : IDisposable
    {
        public UpdateThread UpdateThread { get; }
        public AudioThread AudioThread { get; }
        public DrawThread DrawThread { get; }

        public ThreadRunner(Action<double> onUpdate, Action<double> onAudio, Action<double> onDraw)
        {
            UpdateThread = new UpdateThread(onUpdate, 1000.0);
            AudioThread = new AudioThread(onAudio, 60.0);
            DrawThread = new DrawThread(onDraw, 240.0);
        }

        public void Start()
        {
            UpdateThread.Start();
            AudioThread.Start();
            DrawThread.Start();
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
