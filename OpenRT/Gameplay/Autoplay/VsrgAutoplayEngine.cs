using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Gameplay.Autoplay
{
    /// <summary>A single deterministic key press or release emitted by <see cref="VsrgAutoplayEngine"/>.</summary>
    public readonly record struct VsrgAutoplayAction(byte Column, long ChartTicks, bool IsPress);

    /// <summary>
    /// Stateless/event-driven deterministic autoplay scheduler for VSRG charts.
    /// Emits press/release actions for taps (with short release clamped before the next note on the same lane)
    /// and holds (exact head press and tail release), ignores mines, and never mutates <see cref="HitNote"/> instances.
    /// </summary>
    public sealed class VsrgAutoplayEngine
    {
        /// <summary>Default tap key-down duration (60 ms in ticks) before clamping to the next note on the same lane.</summary>
        public const long DefaultTapHoldTicks = 60L * TimeSpan.TicksPerMillisecond;

        private readonly record struct LaneNote(long StartTicks, long EndTicks, bool IsHold, int OriginalIndex);
        private readonly record struct ScheduledEvent(byte Column, long ChartTicks, bool IsPress, int NoteSeq);

        private readonly VsrgAutoplayAction[] schedule;

        public VsrgAutoplayEngine(IReadOnlyList<HitNote> notes, long tapHoldTicks = DefaultTapHoldTicks)
        {
            schedule = BuildScheduleArray(notes, tapHoldTicks);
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
            long tapHoldTicks = DefaultTapHoldTicks) =>
            Array.AsReadOnly(BuildScheduleArray(notes, tapHoldTicks));

        private static VsrgAutoplayAction[] BuildScheduleArray(IReadOnlyList<HitNote> notes, long tapHoldTicks)
        {
            ArgumentNullException.ThrowIfNull(notes);
            if (tapHoldTicks < 0)
                throw new ArgumentOutOfRangeException(nameof(tapHoldTicks), tapHoldTicks, $"ERR_VSRG_AUTOPLAY_HOLD_DURATION: tapHoldTicks must be non-negative, got {tapHoldTicks}.");

            if (notes.Count == 0)
                return Array.Empty<VsrgAutoplayAction>();

            var byLane = new Dictionary<byte, List<LaneNote>>();
            for (int i = 0; i < notes.Count; i++)
            {
                HitNote note = notes[i];
                NoteType type = note.Type;
                if (type == NoteType.Mine || type == NoteType.Typing)
                    continue;

                long startTicks = note.StartTime.Ticks;
                long endTicks = type == NoteType.Hold ? Math.Max(startTicks, note.EffectiveEndTime.Ticks) : startTicks;
                if (!byLane.TryGetValue(note.Column, out List<LaneNote>? laneList))
                {
                    laneList = new List<LaneNote>();
                    byLane[note.Column] = laneList;
                }
                laneList.Add(new LaneNote(startTicks, endTicks, type == NoteType.Hold, i));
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

                for (int i = 0; i < lane.Count; i++)
                {
                    LaneNote current = lane[i];
                    long startTicks = current.StartTicks;
                    long releaseTicks;

                    if (current.IsHold)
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
