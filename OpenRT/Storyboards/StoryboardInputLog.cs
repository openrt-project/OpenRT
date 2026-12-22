using System;
using System.Collections.Generic;
using OpenRT.Formats;

namespace OpenRT.Storyboards
{
    /// <summary>
    /// One chart-scheduled or live-judged event recorded in a <see cref="StoryboardInputLog"/>.
    /// </summary>
    public readonly record struct OrtbInputEvent(
        long TimeTicks,
        OrtbTrigger Trigger,
        int KeyNumber = OrtbInputEvent.NoKey,
        OrtmNoteKind? NoteType = null,
        byte? JudgmentId = null)
    {
        /// <summary>Sentinel <see cref="KeyNumber"/> for events not tied to a single key (such as typing section boundaries).</summary>
        public const int NoKey = -1;
    }

    /// <summary>
    /// Preallocated, zero-allocation event log split into immutable chart-scheduled events
    /// (<c>note</c>, <c>sectionStart</c>, <c>sectionEnd</c>) and clearable live play events
    /// (<c>press</c>, <c>release</c>, <c>hit</c>, <c>miss</c>).
    /// </summary>
    public sealed class StoryboardInputLog
    {
        public const int DefaultLiveCapacity = 1024;

        internal readonly object SyncRoot = new();
        private readonly OrtbInputEvent[] chartEvents;
        private OrtbInputEvent[] liveEvents;
        private int liveCount;

        public StoryboardInputLog(IReadOnlyList<OrtbInputEvent>? chartEvents = null, int initialLiveCapacity = DefaultLiveCapacity)
        {
            if (initialLiveCapacity < 0)
                throw new ArgumentOutOfRangeException(nameof(initialLiveCapacity), initialLiveCapacity, "ERR_ORTB_LOG_CAPACITY_INVALID: live event capacity must be non-negative.");

            if (chartEvents is null || chartEvents.Count == 0)
            {
                this.chartEvents = Array.Empty<OrtbInputEvent>();
            }
            else
            {
                var buffer = new OrtbInputEvent[chartEvents.Count];
                for (int i = 0; i < chartEvents.Count; i++)
                {
                    OrtbInputEvent ev = chartEvents[i];
                    if (!IsChartTrigger(ev.Trigger))
                        throw new ArgumentException($"ERR_ORTB_INPUT_TRIGGER_INVALID: trigger '{ev.Trigger}' is not a chart-scheduled trigger.", nameof(chartEvents));
                    buffer[i] = ev;
                }
                StableSortByTime(buffer);
                this.chartEvents = buffer;
            }

            liveEvents = initialLiveCapacity == 0 ? Array.Empty<OrtbInputEvent>() : new OrtbInputEvent[initialLiveCapacity];
        }

        /// <summary>
        /// Builds a log populated with immutable <c>note</c>, <c>sectionStart</c>, and <c>sectionEnd</c>
        /// events from a chart's notes and typing sections.
        /// </summary>
        public static StoryboardInputLog FromChart(
            IReadOnlyList<OrtmNote>? notes,
            IReadOnlyList<OrtmTypingSection>? typingSections = null,
            int initialLiveCapacity = DefaultLiveCapacity)
        {
            int noteCount = notes?.Count ?? 0;
            int sectionCount = typingSections?.Count ?? 0;
            int total = noteCount + sectionCount * 2;
            if (total == 0)
                return new StoryboardInputLog(null, initialLiveCapacity);

            var events = new OrtbInputEvent[total];
            int idx = 0;
            if (notes != null)
            {
                for (int i = 0; i < notes.Count; i++)
                {
                    OrtmNote note = notes[i];
                    events[idx++] = new OrtbInputEvent(note.StartTicks, OrtbTrigger.Note, note.Key, note.Kind, null);
                }
            }
            if (typingSections != null)
            {
                for (int i = 0; i < typingSections.Count; i++)
                {
                    OrtmTypingSection section = typingSections[i];
                    events[idx++] = new OrtbInputEvent(section.StartTicks, OrtbTrigger.SectionStart, OrtbInputEvent.NoKey, null, null);
                    events[idx++] = new OrtbInputEvent(section.EndTicks, OrtbTrigger.SectionEnd, OrtbInputEvent.NoKey, null, null);
                }
            }

            return new StoryboardInputLog(events, initialLiveCapacity);
        }

        public int ChartEventCount => chartEvents.Length;
        public int LiveEventCount { get { lock (SyncRoot) return liveCount; } }
        public int LiveCapacity { get { lock (SyncRoot) return liveEvents.Length; } }

        public ReadOnlySpan<OrtbInputEvent> ChartEvents => chartEvents;
        public ReadOnlySpan<OrtbInputEvent> LiveEvents
        {
            get
            {
                lock (SyncRoot)
                    return liveEvents.AsSpan(0, liveCount);
            }
        }

        public static bool IsChartTrigger(OrtbTrigger trigger) =>
            trigger is OrtbTrigger.Note or OrtbTrigger.SectionStart or OrtbTrigger.SectionEnd;

        public static bool IsLiveTrigger(OrtbTrigger trigger) =>
            trigger is OrtbTrigger.Hit or OrtbTrigger.Miss or OrtbTrigger.Press or OrtbTrigger.Release;

        /// <summary>Clears all live play events for a retry without releasing preallocated storage.</summary>
        public void Clear()
        {
            lock (SyncRoot)
                liveCount = 0;
        }

        /// <summary>Appends a live play event (<c>press</c>, <c>release</c>, <c>hit</c>, or <c>miss</c>), keeping the log sorted by <see cref="OrtbInputEvent.TimeTicks"/>.</summary>
        public void Append(OrtbInputEvent inputEvent)
        {
            if (!IsLiveTrigger(inputEvent.Trigger))
                throw new ArgumentException($"ERR_ORTB_INPUT_TRIGGER_INVALID: trigger '{inputEvent.Trigger}' is not a live play trigger.", nameof(inputEvent));

            lock (SyncRoot)
            {
                EnsureLiveCapacity(liveCount + 1);

                if (liveCount == 0 || inputEvent.TimeTicks >= liveEvents[liveCount - 1].TimeTicks)
                {
                    liveEvents[liveCount++] = inputEvent;
                    return;
                }

                // Preserve chronological order if an event (such as a miss expiration) is judged behind a later press.
                int insertAt = UpperBound(liveEvents, liveCount, inputEvent.TimeTicks);
                Array.Copy(liveEvents, insertAt, liveEvents, insertAt + 1, liveCount - insertAt);
                liveEvents[insertAt] = inputEvent;
                liveCount++;
            }
        }

        public void RecordPress(long judgedTimeTicks, byte keyNumber) =>
            Append(new OrtbInputEvent(judgedTimeTicks, OrtbTrigger.Press, keyNumber, null, null));

        public void RecordRelease(long judgedTimeTicks, byte keyNumber) =>
            Append(new OrtbInputEvent(judgedTimeTicks, OrtbTrigger.Release, keyNumber, null, null));

        public void RecordHit(long judgedTimeTicks, byte keyNumber, OrtmNoteKind noteType, byte judgmentId) =>
            Append(new OrtbInputEvent(judgedTimeTicks, OrtbTrigger.Hit, keyNumber, noteType, judgmentId));

        public void RecordMiss(long judgedTimeTicks, byte keyNumber, OrtmNoteKind noteType, byte judgmentId = 5) =>
            Append(new OrtbInputEvent(judgedTimeTicks, OrtbTrigger.Miss, keyNumber, noteType, judgmentId));

        /// <summary>Returns the slice of chart-scheduled events with <see cref="OrtbInputEvent.TimeTicks"/> in <c>[minTimeTicks, maxTimeTicks]</c>.</summary>
        public ReadOnlySpan<OrtbInputEvent> GetChartEventsInRange(long minTimeTicks, long maxTimeTicks) =>
            SliceRange(chartEvents, chartEvents.Length, minTimeTicks, maxTimeTicks);

        /// <summary>Returns the slice of live play events with <see cref="OrtbInputEvent.TimeTicks"/> in <c>[minTimeTicks, maxTimeTicks]</c>.</summary>
        public ReadOnlySpan<OrtbInputEvent> GetLiveEventsInRange(long minTimeTicks, long maxTimeTicks) =>
            SliceRange(liveEvents, liveCount, minTimeTicks, maxTimeTicks);

        private void EnsureLiveCapacity(int required)
        {
            if (required <= liveEvents.Length)
                return;
            int next = liveEvents.Length == 0 ? DefaultLiveCapacity : liveEvents.Length * 2;
            if (next < required)
                next = required;
            Array.Resize(ref liveEvents, next);
        }

        private static ReadOnlySpan<OrtbInputEvent> SliceRange(OrtbInputEvent[] items, int count, long minTimeTicks, long maxTimeTicks)
        {
            if (count == 0 || minTimeTicks > maxTimeTicks)
                return ReadOnlySpan<OrtbInputEvent>.Empty;

            int lower = LowerBound(items, count, minTimeTicks);
            if (lower >= count || items[lower].TimeTicks > maxTimeTicks)
                return ReadOnlySpan<OrtbInputEvent>.Empty;

            int upper = UpperBound(items, count, maxTimeTicks);
            return upper > lower ? items.AsSpan(lower, upper - lower) : ReadOnlySpan<OrtbInputEvent>.Empty;
        }

        private static int LowerBound(OrtbInputEvent[] items, int count, long timeTicks)
        {
            int lo = 0, hi = count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (items[mid].TimeTicks < timeTicks) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private static int UpperBound(OrtbInputEvent[] items, int count, long timeTicks)
        {
            int lo = 0, hi = count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (items[mid].TimeTicks <= timeTicks) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private static void StableSortByTime(OrtbInputEvent[] items)
        {
            if (items.Length <= 1)
                return;
            // Index-keyed sort preserves input order for equal timestamps across all chart events.
            var indices = new int[items.Length];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            Array.Sort(indices, (a, b) =>
            {
                int cmp = items[a].TimeTicks.CompareTo(items[b].TimeTicks);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });
            var sorted = new OrtbInputEvent[items.Length];
            for (int i = 0; i < indices.Length; i++) sorted[i] = items[indices[i]];
            Array.Copy(sorted, items, items.Length);
        }
    }
}
