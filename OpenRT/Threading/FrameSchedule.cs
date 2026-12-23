using System;

namespace OpenRT.Threading
{
    /// <summary>
    /// When each tick of a paced thread is due: one period after the one before was due, not after it ended, so the rate
    /// holds however long the ticks take. It holds no clock; the caller passes the time, in ticks of the clock whose rate it
    /// gave.
    /// </summary>
    public struct FrameSchedule
    {
        // A wait can end later than it was asked to by more than a whole period of a high rate (a few thousand frames a
        // second have periods under a millisecond). Lateness up to this is made up by the ticks that follow.
        private const double CatchUpMs = 2.0;

        private readonly long ticksPerSecond;
        private long due;

        public FrameSchedule(long ticksPerSecond, long now)
        {
            this.ticksPerSecond = ticksPerSecond;
            due = now;
        }

        /// <summary>
        /// The time to wait for after a tick that ends at <paramref name="now"/>, at <paramref name="targetHz"/> ticks a second;
        /// <paramref name="now"/> itself when the rate is not limited. A thread that has fallen further behind than it can make
        /// up starts a new schedule instead of rushing to catch up.
        /// </summary>
        public long Next(long now, double targetHz)
        {
            if (!(targetHz > 0.0)) return due = now;
            long period = (long)(ticksPerSecond / targetHz);
            due += period;
            if (now - due > Math.Max(period, (long)(ticksPerSecond * CatchUpMs / 1000.0))) due = now;
            return due;
        }
    }
}
