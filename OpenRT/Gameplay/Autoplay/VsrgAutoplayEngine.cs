using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay.Autoplay
{
    /// <summary>A single deterministic key press or release emitted by <see cref="VsrgAutoplayEngine"/>.</summary>
    public readonly record struct VsrgAutoplayAction(byte Column, long ChartTicks, bool IsPress);

    /// <summary>
    /// Stateless/event-driven deterministic autoplay scheduler for VSRG charts.
    /// Emits press/release actions for taps (with short release clamped before the next note on the same lane)
    /// and holds (exact head press and tail release), presses a roll again and again until its end without hitting a mine,
    /// and never mutates <see cref="HitNote"/> instances.
    /// </summary>
    public sealed class VsrgAutoplayEngine
    {
        /// <summary>Default tap key-down duration (60 ms in ticks) before clamping to the next note on the same lane.</summary>
        public const long DefaultTapHoldTicks = 60L * TimeSpan.TicksPerMillisecond;

        /// <summary>
        /// How often a roll is pressed where no mine is near, in real milliseconds: five times a second, well inside the
        /// <see cref="LiveRolls.LifeMs"/> one press keeps it alive.
        /// </summary>
        public const int RollPressMs = 200;

        /// <summary>
        /// The most presses the rolls of a chart get after their heads, because a file may hold a roll that lasts for years.
        /// Every lane has an equal share of them, so such a roll takes none from the other lanes.
        /// </summary>
        public const int MaxRollPresses = 100_000;

        private readonly record struct LaneNote(long StartTicks, long EndTicks, NoteType Type, int OriginalIndex);
        private readonly record struct ScheduledEvent(byte Column, long ChartTicks, bool IsPress, int NoteSeq);

        private readonly VsrgAutoplayAction[] schedule;

        /// <param name="ratePermille">The speed of the play, which a roll's presses follow: its life is real time.</param>
        public VsrgAutoplayEngine(IReadOnlyList<HitNote> notes, long tapHoldTicks = DefaultTapHoldTicks, int ratePermille = 1000)
        {
            schedule = BuildScheduleArray(notes, tapHoldTicks, ratePermille);
        }

        /// <summary>Full precomputed chronological sequence of autoplay actions.</summary>
        public IReadOnlyList<VsrgAutoplayAction> Schedule => Array.AsReadOnly(schedule);

        /// <summary>Index of the next action in <see cref="Schedule"/> not yet drained.</summary>
        public int NextActionIndex { get; private set; }

        /// <summary>True once all scheduled actions have been drained.</summary>
        public bool IsComplete => NextActionIndex >= schedule.Length;

        /// <summary>Rewinds the event cursor back to the beginning of <see cref="Schedule"/>.</summary>
        public void Reset() => NextActionIndex = 0;

        /// <summary>
        /// Appends every action with <c>ChartTicks &lt;= currentChartTicks</c> to <paramref name="destination"/> in
        /// chronological order, advancing <see cref="NextActionIndex"/>. Returns the number of actions drained.
        /// </summary>
        public int DrainDueActions(long currentChartTicks, List<VsrgAutoplayAction> destination)
        {
            ArgumentNullException.ThrowIfNull(destination);
            int count = 0;
            while (NextActionIndex < schedule.Length && schedule[NextActionIndex].ChartTicks <= currentChartTicks)
            {
                destination.Add(schedule[NextActionIndex++]);
                count++;
            }
            return count;
        }

        /// <summary>
        /// Invokes <paramref name="onAction"/> for every action with <c>ChartTicks &lt;= currentChartTicks</c> in
        /// chronological order, advancing <see cref="NextActionIndex"/>. Returns the number of actions drained.
        /// </summary>
        public int DrainDueActions(long currentChartTicks, Action<VsrgAutoplayAction> onAction)
        {
            ArgumentNullException.ThrowIfNull(onAction);
            int count = 0;
            while (NextActionIndex < schedule.Length && schedule[NextActionIndex].ChartTicks <= currentChartTicks)
            {
                onAction(schedule[NextActionIndex++]);
                count++;
            }
            return count;
        }

        /// <summary>
        /// Deterministically generates the complete autoplay press/release schedule for <paramref name="notes"/>
        /// without mutating any <see cref="HitNote"/>.
        /// </summary>
        public static IReadOnlyList<VsrgAutoplayAction> GenerateSchedule(
            IReadOnlyList<HitNote> notes,
            long tapHoldTicks = DefaultTapHoldTicks,
            int ratePermille = 1000) =>
            Array.AsReadOnly(BuildScheduleArray(notes, tapHoldTicks, ratePermille));

        private static VsrgAutoplayAction[] BuildScheduleArray(IReadOnlyList<HitNote> notes, long tapHoldTicks, int ratePermille)
        {
            ArgumentNullException.ThrowIfNull(notes);
            if (tapHoldTicks < 0)
                throw new ArgumentOutOfRangeException(nameof(tapHoldTicks), tapHoldTicks, $"ERR_VSRG_AUTOPLAY_HOLD_DURATION: tapHoldTicks must be non-negative, got {tapHoldTicks}.");

            if (notes.Count == 0)
                return Array.Empty<VsrgAutoplayAction>();

            var byLane = new Dictionary<byte, List<LaneNote>>();
            var mines = new Dictionary<byte, List<long>>();
            for (int i = 0; i < notes.Count; i++)
            {
                HitNote note = notes[i];
                NoteType type = note.Type;
                if (type == NoteType.Typing)
                    continue;

                long startTicks = note.StartTime.Ticks;
                if (type == NoteType.Mine)
                {
                    if (!mines.TryGetValue(note.Column, out List<long>? laneMines))
                        mines[note.Column] = laneMines = new List<long>();
                    laneMines.Add(startTicks);
                    continue;
                }

                long endTicks = type.HasLength() ? Math.Max(startTicks, note.EffectiveEndTime.Ticks) : startTicks;
                if (!byLane.TryGetValue(note.Column, out List<LaneNote>? laneList))
                {
                    laneList = new List<LaneNote>();
                    byLane[note.Column] = laneList;
                }
                laneList.Add(new LaneNote(startTicks, endTicks, type, i));
            }

            if (byLane.Count == 0)
                return Array.Empty<VsrgAutoplayAction>();

            var events = new List<ScheduledEvent>(notes.Count * 2);
            int noteSeq = 0;

            foreach (KeyValuePair<byte, List<LaneNote>> pair in byLane)
            {
                byte col = pair.Key;
                List<LaneNote> lane = pair.Value;
                lane.Sort(static (a, b) =>
                {
                    int cmp = a.StartTicks.CompareTo(b.StartTicks);
                    return cmp != 0 ? cmp : a.OriginalIndex.CompareTo(b.OriginalIndex);
                });

                if (lane.Exists(static note => note.Type == NoteType.Roll))
                    lane = WithRollPresses(lane, mines.GetValueOrDefault(col), ratePermille, MaxRollPresses / byLane.Count);

                for (int i = 0; i < lane.Count; i++)
                {
                    LaneNote current = lane[i];
                    long startTicks = current.StartTicks;
                    long releaseTicks;

                    if (current.Type == NoteType.Hold)
                    {
                        releaseTicks = current.EndTicks;
                    }
                    else
                    {
                        releaseTicks = startTicks + tapHoldTicks;
                        long? nextStart = FindNextStrictStartTicks(lane, i, startTicks);
                        if (nextStart is long next && releaseTicks >= next)
                            releaseTicks = startTicks + ((next - startTicks) / 2);
                    }

                    int seq = noteSeq++;
                    events.Add(new ScheduledEvent(col, startTicks, IsPress: true, seq));
                    events.Add(new ScheduledEvent(col, releaseTicks, IsPress: false, seq));
                }
            }

            events.Sort(static (a, b) =>
            {
                int cmp = a.ChartTicks.CompareTo(b.ChartTicks);
                if (cmp != 0) return cmp;
                cmp = a.Column.CompareTo(b.Column);
                if (cmp != 0) return cmp;
                cmp = a.NoteSeq.CompareTo(b.NoteSeq);
                if (cmp != 0) return cmp;
                // Same note with zero duration: press must precede release.
                return b.IsPress.CompareTo(a.IsPress);
            });

            var result = new VsrgAutoplayAction[events.Count];
            for (int i = 0; i < events.Count; i++)
                result[i] = new VsrgAutoplayAction(events[i].Column, events[i].ChartTicks, events[i].IsPress);

            return result;
        }

        /// <summary>
        /// The notes of a lane with a tap for every press that keeps its rolls alive. The presses of all its notes feed a live
        /// roll, so the lane has one life, which each press starts again. The next press is at the latest moment within
        /// <see cref="RollPressMs"/> that no mine is near, or else at the first one after that. A roll whose life ends before
        /// such a moment is dropped and gets no more presses, because without a live roll they could count for the next note.
        /// </summary>
        /// <param name="lane">The notes without the mines, by start.</param>
        /// <param name="mines">When the mines of the lane are.</param>
        /// <param name="most">How many presses may be added.</param>
        private static List<LaneNote> WithRollPresses(List<LaneNote> lane, List<long>? mines, int ratePermille, int most)
        {
            long step = Math.Max(1L, (long)RollPressMs * ratePermille * 10L);
            long life = LiveRolls.LifeTicks(ratePermille);
            long reach = LiveRolls.ReachTicks(ratePermille);
            List<(long First, long Last)> closed = NearMines(mines, VsrgRulesetRegistry.MineWindowTicks(ratePermille));
            int nextClosed = 0;

            var result = new List<LaneNote>(lane.Count);
            long rollEnd = long.MinValue;
            long deadline = long.MinValue;
            long keyUp = long.MinValue;
            for (int i = 0; i < lane.Count; i++)
            {
                LaneNote note = lane[i];
                result.Add(note);

                // A key that is down cannot be pressed: the first of notes that start together has the press, and a hold keeps it.
                if (note.StartTicks >= keyUp && (i == 0 || lane[i - 1].StartTicks != note.StartTicks))
                {
                    if (note.StartTicks > deadline) rollEnd = long.MinValue;
                    if (note.Type == NoteType.Roll) rollEnd = Math.Max(rollEnd, note.EndTicks);
                    deadline = note.StartTicks + life;
                }
                if (note.Type == NoteType.Hold) keyUp = Math.Max(keyUp, note.EndTicks);

                long next = i + 1 < lane.Count ? lane[i + 1].StartTicks : long.MaxValue;
                if (next == note.StartTicks) continue;

                // A press within reach of the next note would be that note's, whose own press feeds the roll as well.
                long limit = Math.Min(rollEnd, next - reach);
                long needed = Math.Min(rollEnd, next);
                long last = Math.Max(note.StartTicks, keyUp);
                while (last + step < limit || deadline < needed)
                {
                    long press = Math.Min(Math.Min(last + step, deadline), limit - 1);
                    while (nextClosed < closed.Count && closed[nextClosed].Last < press) nextClosed++;
                    if (nextClosed < closed.Count && closed[nextClosed].First <= press)
                    {
                        press = closed[nextClosed].First - 1;
                        if (press <= last) press = closed[nextClosed].Last + 1;
                    }
                    if (press <= last || press > deadline || press >= limit || most == 0) break;

                    result.Add(new LaneNote(press, press, NoteType.Tap, note.OriginalIndex));
                    most--;
                    last = press;
                    deadline = press + life;
                }
            }
            return result;
        }

        // The stretches in which a press would hit a mine, both ends included, in order and with a free moment between any two.
        private static List<(long First, long Last)> NearMines(List<long>? mines, long window)
        {
            var closed = new List<(long First, long Last)>();
            if (mines == null) return closed;
            mines.Sort();
            foreach (long mine in mines)
            {
                if (closed.Count > 0 && mine - window <= closed[^1].Last + 1)
                    closed[^1] = (closed[^1].First, mine + window);
                else
                    closed.Add((mine - window, mine + window));
            }
            return closed;
        }

        private static long? FindNextStrictStartTicks(List<LaneNote> lane, int currentIndex, long startTicks)
        {
            for (int j = currentIndex + 1; j < lane.Count; j++)
            {
                if (lane[j].StartTicks > startTicks)
                    return lane[j].StartTicks;
            }
            return null;
        }
    }
}
