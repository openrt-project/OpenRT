using System;

namespace OpenRT.Threading
{
    public class AudioThread : GameThread
    {
        private readonly Action<double> audioCallback;

        public AudioThread(Action<double> audioCallback, double targetHz = 60.0)
            : base("AudioThread", targetHz)
        {
            this.audioCallback = audioCallback;
        }

        protected override void OnTick(double elapsedMs)
        {
            audioCallback(elapsedMs);
        }
    }
}
