using System;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// A point in the gap between two notes as a fraction of whole numbers, from the older to the newer: 1/2 is halfway
    /// and 1/1 the newer note's own time.
    /// </summary>
    public readonly record struct NoteSwitchPoint(int Numerator, int Denominator);

    /// <summary>
    /// Chooses the note a press counts for among the open notes of its lane or key that lie within the press window. They
    /// are offered in order of start, and in the judging order (<see cref="JudgingOrder"/>) on equal starts.
    /// </summary>
    /// <remarks>
    /// Without a switch point the first one offered is chosen. With one, of the nearest note at or before the press and the
    /// nearest one after it, the older is chosen while the press lies before that point of the gap, and the newer from
    /// there on. A note with no such partner is chosen as it is.
    /// </remarks>
    internal struct NoteChoice
    {
        private readonly long pressTicks;
        private readonly NoteSwitchPoint? switchPoint;
        private long chosenStartTicks;

        public NoteChoice(long pressTicks, NoteSwitchPoint? switchPoint)
        {
            this.pressTicks = pressTicks;
            this.switchPoint = switchPoint;
            chosenStartTicks = 0L;
            Note = -1;
        }

        /// <summary>The chosen note, or -1 when none was offered.</summary>
        public int Note { get; private set; }

        /// <summary>Takes the next open note into account. Returns false once no later note can change the choice.</summary>
        public bool Offer(int note, long startTicks)
        {
            if (switchPoint is not { } at)
            {
                Note = note;
                return false;
            }

            if (startTicks > pressTicks)
            {
                // Both sides are multiplied out, so that nothing is rounded.
                if (Note < 0
                    || ((Int128)pressTicks - chosenStartTicks) * at.Denominator >= ((Int128)startTicks - chosenStartTicks) * at.Numerator)
                {
                    Note = note;
                }
                return false;
            }

            if (Note < 0 || startTicks > chosenStartTicks)
            {
                Note = note;
                chosenStartTicks = startTicks;
            }
            return true;
        }
    }
}
