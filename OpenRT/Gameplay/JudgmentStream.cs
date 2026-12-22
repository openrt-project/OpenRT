namespace OpenRT.Gameplay
{
    /// <summary>
    /// The one stream of judgments a player reads at the top of the playfield: a note's indicator and a typing section's popup
    /// share the place, and the newest judgment, by the chart time it was made, replaces the other at once. A judgment whose text
    /// the settings hide still counts as a newer one. All times are chart milliseconds on the clock judgments are made on;
    /// <see cref="None"/> stands for no judgment.
    /// </summary>
    public static class JudgmentStream
    {
        /// <summary>The time of a judgment that was never made; older than every real one.</summary>
        public const double None = double.NegativeInfinity;

        /// <summary>
        /// Whether a typing judgment made at <paramref name="typingJudgedMs"/> has been replaced by a note judgment made at
        /// <paramref name="noteJudgedMs"/>: only a strictly newer note judgment does, so a note and a typing section judged at the
        /// same moment leave the typing popup, which carries the speed.
        /// </summary>
        public static bool NoteReplacesTyping(double noteJudgedMs, double typingJudgedMs) => noteJudgedMs > typingJudgedMs;

        /// <summary>
        /// Whether a note judgment made at <paramref name="noteJudgedMs"/> has been replaced by a typing judgment made at
        /// <paramref name="typingJudgedMs"/>: a typing judgment made at the same moment or later does.
        /// </summary>
        public static bool TypingReplacesNote(double typingJudgedMs, double noteJudgedMs) => typingJudgedMs >= noteJudgedMs;
    }

    /// <summary>
    /// The times of the last note judgments made for the top-of-playfield indicator, whatever their text shows. The update thread
    /// records and the draw thread asks for the newest one that has reached the render clock, which differs from the judging clock
    /// by the visual offset (up to a second either way, times the rate), so a judgment still ahead of the render clock replaces
    /// nothing yet. A slot is one double, which a 64-bit runtime reads and writes whole; a read that misses a record in flight is
    /// one frame late.
    /// </summary>
    public sealed class NoteJudgmentLog
    {
        // Enough for the judgments of a dense chart made while the render clock trails by a full second. When more are made in
        // that time, the newest one reached is overwritten and a typing popup is cut only once the oldest one kept is reached.
        private const int Capacity = 64;

        private readonly double[] times = new double[Capacity];
        private int next;

        public NoteJudgmentLog() => Clear();

        /// <summary>Notes a judgment made at <paramref name="judgedMs"/>.</summary>
        public void Record(double judgedMs)
        {
            times[next % Capacity] = judgedMs;
            next = (next + 1) % Capacity;
        }

        /// <summary>The newest recorded time that is not after <paramref name="renderTimeMs"/>, or <see cref="JudgmentStream.None"/>.</summary>
        public double LatestAtOrBefore(double renderTimeMs)
        {
            double latest = JudgmentStream.None;
            for (int i = 0; i < Capacity; i++)
            {
                double judged = times[i];
                if (judged <= renderTimeMs && judged > latest) latest = judged;
            }
            return latest;
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) times[i] = JudgmentStream.None;
            next = 0;
        }
    }
}
