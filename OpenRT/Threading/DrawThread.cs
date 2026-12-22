using System;

namespace OpenRT.Threading
{
    /// <summary>
    /// Renders frames off the main thread, so the main thread can pump window events about every
    /// millisecond instead of once per vsync-blocked frame.
    /// </summary>
    public class DrawThread : GameThread
    {
        private readonly Action<double> drawCallback;

        public DrawThread(Action<double> drawCallback, double targetHz = 240.0)
            : base("DrawThread", targetHz)
        {
            this.drawCallback = drawCallback;
        }

        protected override void OnTick(double elapsedMs)
        {
            drawCallback(elapsedMs);
        }
    }
}
