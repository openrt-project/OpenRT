using System;
using System.Collections.Generic;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// One moment a key is pressed or released, for simultaneity detection. A tap or catch contributes one event at its
    /// time; a hold contributes two, its start and its end, both with <paramref name="IsHold"/> set.
    /// </summary>
    public readonly record struct SimultaneityEvent(string Key, TimeSpan Time, bool IsHold);

    /// <summary>
    /// Finds the stretches of a chart where more than one key is hit at once. A cluster is an event and every later
    /// event at most <see cref="Window"/> after it; a cluster counts when it holds more than one distinct key. The
    /// window is anchored at the cluster's first time, so a long run of events a millisecond apart splits into several
    /// clusters rather than growing without end.
    /// </summary>
    public sealed class SimultaneousNotes
    {
        /// <summary>Largest distance between a cluster's first event and a later one in it.</summary>
        public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(1);

        private readonly List<(TimeSpan Start, TimeSpan End)> clusters = new();

        /// <summary>
        /// Builds the clusters from <paramref name="events"/>, in any order. When <paramref name="ignoreHolds"/> is set,
        /// hold events are dropped before clustering, so holds never make a note simultaneous.
        /// </summary>
        public SimultaneousNotes(IEnumerable<SimultaneityEvent> events, bool ignoreHolds)
        {
            var kept = new List<SimultaneityEvent>();
            foreach (var e in events)
            {
                if (ignoreHolds && e.IsHold) continue;
                kept.Add(e);
            }
            kept.Sort((a, b) => a.Time.CompareTo(b.Time));

            int i = 0;
            while (i < kept.Count)
            {
                var start = kept[i].Time;
                var end = start;
                var keys = new HashSet<string>(StringComparer.Ordinal) { kept[i].Key };
                i++;
                while (i < kept.Count && kept[i].Time - start <= Window)
                {
                    end = kept[i].Time;
                    keys.Add(kept[i].Key);
                    i++;
                }
                if (keys.Count > 1) clusters.Add((start, end));
            }
        }

        /// <summary>True when <paramref name="time"/> lies within [start, end], both inclusive, of a counting cluster.</summary>
        public bool IsSimultaneous(TimeSpan time)
        {
            // Clusters are sorted and never overlap, so only the last one starting at or before the time can contain it.
            int lo = 0, hi = clusters.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (clusters[mid].Start <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo > 0 && time <= clusters[lo - 1].End;
        }
    }
}
