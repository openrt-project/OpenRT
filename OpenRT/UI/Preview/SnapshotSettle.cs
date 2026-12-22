using OpenRT.UI.Kit;

namespace OpenRT.UI.Preview
{
    /// <summary>What <see cref="SnapshotSettle.Check"/> says about the screen of a step.</summary>
    public enum SettleVerdict
    {
        /// <summary>Keep waiting: the screen is busy or has not been drawn enough since the step began.</summary>
        Waiting,

        /// <summary>The screen has stayed idle for <see cref="SnapshotSettle.IdleFramesNeeded"/> drawn frames.</summary>
        Settled,

        /// <summary>The step's time limit passed before the screen settled.</summary>
        TimedOut
    }

    /// <summary>
    /// Decides when a visual snapshot of a still screen may be taken: once the screen has reported idle for
    /// <see cref="IdleFramesNeeded"/> consecutive drawn frames, counting only frames that began after the step changed the screen,
    /// and at the latest when the step's time limit passes. The draw thread feeds it one <see cref="FrameBegan"/> and one
    /// <see cref="FrameDrawn"/> per frame; the thread that runs the steps calls <see cref="Start"/> and <see cref="Check"/>. Thread-safe.
    /// </summary>
    public sealed class SnapshotSettle
    {
        /// <summary>
        /// Idle frames in a row that make a screen settled. One frame can be idle by chance (an ease whose last step lands exactly, a
        /// request not yet made), and the next frame shows what the first one did.
        /// </summary>
        public const int IdleFramesNeeded = 2;

        private readonly object sync = new();
        private long framesBegun;
        private long currentFrame;
        private long firstCountedFrame = long.MaxValue;
        private int idleRun;
        private int framesCounted;
        private BusySource lastBusy;
        private double startMs;
        private double limitMs;

        /// <summary>
        /// Begins judging a step whose enter action has just run: frames that began earlier, even if they end now, show the screen
        /// as it was and never count. <paramref name="startMs"/> and <paramref name="limitMs"/> are in the clock <see cref="Check"/> uses.
        /// </summary>
        /// <param name="startMs">When the step began.</param>
        /// <param name="limitMs">How long after <paramref name="startMs"/> the step stops waiting for the screen to settle.</param>
        public void Start(double startMs, double limitMs)
        {
            lock (sync)
            {
                this.startMs = startMs;
                this.limitMs = limitMs;
                firstCountedFrame = framesBegun + 1;
                idleRun = 0;
                framesCounted = 0;
                lastBusy = BusySource.None;
            }
        }

        /// <summary>Notes that the draw thread starts a frame.</summary>
        public void FrameBegan()
        {
            lock (sync) currentFrame = ++framesBegun;
        }

        /// <summary>Notes that the frame started last has been drawn, with the sources that reported busy while it was.</summary>
        public void FrameDrawn(BusySource busy)
        {
            lock (sync)
            {
                if (currentFrame < firstCountedFrame) return;
                framesCounted++;
                lastBusy = busy;
                idleRun = busy == BusySource.None ? idleRun + 1 : 0;
            }
        }

        /// <summary>
        /// The verdict at <paramref name="nowMs"/>. A screen that is settled in the frame its limit passes counts as settled, not
        /// as timed out.
        /// </summary>
        public SettleVerdict Check(double nowMs)
        {
            lock (sync)
            {
                if (idleRun >= IdleFramesNeeded) return SettleVerdict.Settled;
                return nowMs - startMs >= limitMs ? SettleVerdict.TimedOut : SettleVerdict.Waiting;
            }
        }

        /// <summary>The sources that reported busy in the last counted frame; <see cref="BusySource.None"/> before any.</summary>
        public BusySource LastBusy
        {
            get
            {
                lock (sync) return lastBusy;
            }
        }

        /// <summary>How many frames that began after <see cref="Start"/> have been drawn.</summary>
        public int FramesCounted
        {
            get
            {
                lock (sync) return framesCounted;
            }
        }
    }
}
