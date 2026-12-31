using System;
using System.Collections.Generic;
using System.Threading;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// The rolls of one play that are alive, and until when. A roll whose head was hit is alive for <see cref="LifeMs"/> of
    /// real time from the later of the head's time and its press, and every new press of its lane starts that time again. A
    /// roll is kept when its life reaches its end, and dropped when it runs out before. All times are judged ticks on the
    /// press clock. <c>docs/formats/ortr.md</c> gives the rule.
    /// </summary>
    /// <remarks>
    /// Only the constructor allocates. <see cref="LifeLeft"/> may be read from another thread than the one that judges.
    /// </remarks>
    internal sealed class LiveRolls
    {
        /// <summary>How long one press keeps a roll alive, in real milliseconds.</summary>
        public const int LifeMs = 500;

        /// <summary>
        /// How far from a press, in real milliseconds, a note of a lane with a live roll may be to take that press.
        /// </summary>
        public const int NextNoteReachMs = 135;

        private const long NotStarted = long.MinValue;

        private struct Roll
        {
            public int Slot;
            public int Place;
            public byte Column;
            public long EndTicks;
            public long Deadline;
        }

        private readonly long lifeTicks;
        private readonly long reachTicks;
        private readonly IReadOnlyList<VsrgNoteEntry> notes;
        private readonly int[] places;
        private readonly Roll[] alive;
        // By slot, for drawing and for the result of the end.
        private readonly long[] deadlines;
        private readonly int[] headGrades;
        private readonly long[] headErrors;
        private int count;

        /// <param name="notes">The notes of the play by slot.</param>
        /// <param name="places">The place of each slot in the judging order (<see cref="JudgingOrder.PlacesOf(IReadOnlyList{VsrgNoteEntry})"/>).</param>
        /// <param name="ratePermille">The speed of the play, 1000 for 1.0x.</param>
        public LiveRolls(IReadOnlyList<VsrgNoteEntry> notes, int[] places, int ratePermille)
        {
            this.notes = notes;
            this.places = places;
            lifeTicks = LifeTicks(ratePermille);
            reachTicks = ReachTicks(ratePermille);

            int rolls = 0;
            for (int i = 0; i < notes.Count; i++)
            {
                if (notes[i].Type == NoteType.Roll) rolls++;
            }

            alive = new Roll[rolls];
            int slots = rolls == 0 ? 0 : notes.Count;
            deadlines = new long[slots];
            Array.Fill(deadlines, NotStarted);
            headGrades = new int[slots];
            headErrors = new long[slots];
        }

        /// <summary>The life of a roll in chart ticks at a playback speed.</summary>
        public static long LifeTicks(int ratePermille) => checked((long)LifeMs * ratePermille * 10L);

        /// <summary><see cref="NextNoteReachMs"/> in chart ticks at a playback speed.</summary>
        public static long ReachTicks(int ratePermille) => checked((long)NextNoteReachMs * ratePermille * 10L);

        /// <summary>Makes the roll of <paramref name="slot"/> alive once its head was hit.</summary>
        /// <param name="headGrade">The judgment of the head, as the ruleset numbers it, for the result of the end.</param>
        public void Start(int slot, long pressedTicks, int headGrade, long headErrorTicks)
        {
            VsrgNoteEntry note = notes[slot];
            long deadline = After(Math.Max(note.StartTicks, pressedTicks));
            alive[count++] = new Roll
            {
                Slot = slot,
                Place = places[slot],
                Column = note.Column,
                EndTicks = note.EndTicks,
                Deadline = deadline
            };
            headGrades[slot] = headGrade;
            headErrors[slot] = headErrorTicks;
            Volatile.Write(ref deadlines[slot], deadline);
        }

        public int HeadGrade(int slot) => headGrades[slot];

        public long HeadErrorTicks(int slot) => headErrors[slot];

        /// <summary>Fills up the live rolls of a lane for a new press, and says whether there is one.</summary>
        public bool Press(byte column, long pressedTicks)
        {
            bool fed = false;
            for (int i = 0; i < count; i++)
            {
                if (alive[i].Column != column) continue;
                // A head pressed early is alive from its own time on, which an earlier press does not shorten.
                alive[i].Deadline = Math.Max(alive[i].Deadline, After(pressedTicks));
                Volatile.Write(ref deadlines[alive[i].Slot], alive[i].Deadline);
                fed = true;
            }
            return fed;
        }

        /// <summary>Whether a roll has not been settled yet: its end is still to come.</summary>
        public bool AnyIsAlive => count > 0;

        /// <summary>Whether a live roll is dropped unless its lane is pressed once more.</summary>
        public bool AnyNeedsAPress
        {
            get
            {
                for (int i = 0; i < count; i++)
                {
                    if (alive[i].Deadline < alive[i].EndTicks) return true;
                }
                return false;
            }
        }

        /// <summary>Whether a live roll of the lane keeps a press from the note that starts at <paramref name="noteStartTicks"/>.</summary>
        public bool KeepsFrom(byte column, long noteStartTicks, long pressedTicks)
        {
            for (int i = 0; i < count; i++)
            {
                if (alive[i].Column != column) continue;
                return Int128.Abs((Int128)pressedTicks - noteStartTicks) > reachTicks;
            }
            return false;
        }

        /// <summary>
        /// The roll that is settled first among those overdue at the raw tick <paramref name="rawTicks"/>: at its end when
        /// its life reaches it, else when its life runs out. Of equal ticks the first in the judging order goes first.
        /// </summary>
        /// <param name="offsetTicks">What lies between the press clock and the raw clock.</param>
        /// <param name="drainAll">Settles every live roll, at the end of a play.</param>
        /// <param name="index">The place to give <see cref="Remove"/>.</param>
        /// <param name="atTicks">The judged tick the roll is settled at.</param>
        /// <param name="kept">Whether the roll was alive at its end.</param>
        public bool TryNextDue(long rawTicks, long offsetTicks, bool drainAll, out int index, out long atTicks, out bool kept)
        {
            index = -1;
            atTicks = 0L;
            kept = false;
            for (int i = 0; i < count; i++)
            {
                bool reaches = alive[i].Deadline >= alive[i].EndTicks;
                long due = reaches ? alive[i].EndTicks : alive[i].Deadline;
                if (!drainAll && (Int128)due + offsetTicks >= rawTicks) continue;
                if (index >= 0 && (due > atTicks || (due == atTicks && alive[i].Place > alive[index].Place))) continue;

                index = i;
                atTicks = due;
                kept = reaches;
            }
            return index >= 0;
        }

        /// <summary>Takes a settled roll out and returns its slot.</summary>
        public int Remove(int index)
        {
            int slot = alive[index].Slot;
            alive[index] = alive[--count];
            return slot;
        }

        /// <summary>The share of its life the roll of <paramref name="slot"/> has left at a judged tick, 0 to 1.</summary>
        public double LifeLeft(int slot, long judgedTicks)
        {
            if ((uint)slot >= (uint)deadlines.Length) return 1.0;
            long deadline = Volatile.Read(ref deadlines[slot]);
            if (deadline == NotStarted) return 1.0;
            return Math.Clamp((deadline - (double)judgedTicks) / lifeTicks, 0.0, 1.0);
        }

        private long After(long ticks) => ticks > long.MaxValue - lifeTicks ? long.MaxValue : ticks + lifeTicks;
    }
}
