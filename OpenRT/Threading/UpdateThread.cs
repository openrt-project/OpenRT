using System;

namespace OpenRT.Threading
{
    public class UpdateThread : GameThread
    {
        private readonly Action<double> updateCallback;

        public UpdateThread(Action<double> updateCallback, double targetHz = 1000.0)
            : base("UpdateThread", targetHz)
        {
            this.updateCallback = updateCallback;
        }

        protected override void OnTick(double elapsedMs)
        {
            updateCallback(elapsedMs);
        }
    }
}
