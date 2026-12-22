using System;
using System.Collections.Generic;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The order in which a list's art is loaded. The screen asks for what it draws on every frame; a request that is
    /// not repeated in the next frame has scrolled away and is dropped without ever reaching a worker, so a fast
    /// scroll costs nothing for the rows it passes over. A request can also wait until it has been asked for without a
    /// break for a settle time, which keeps a selection moving quickly from loading every large image it crosses.
    /// Workers take the highest priority first, and among equals the newest request, because the rows that just
    /// came into view are the ones the player is looking at. The number of requests can be bounded; a request for a new key
    /// is refused while the queue is full. Thread-safe.
    /// </summary>
    public sealed class ArtLoadQueue<TKey, TJob> where TKey : notnull
    {
        private sealed class Entry
        {
            public TJob Job = default!;
            public long Sequence;
            public int Priority;
            public double WantedSinceMs;
            public double SettleMs;
            public long LastWantedFrame;
            public bool InFlight;
        }

        private readonly Dictionary<TKey, Entry> entries;
        private readonly object sync = new();
        private readonly int staleFrames;
        private readonly int maxEntries;
        private long frame;
        private long sequence;

        /// <param name="staleFrames">How many frames a request survives without being asked for again; 1 keeps only what the previous frame asked for.</param>
        /// <param name="comparer">How keys are told apart; null for the key type's own equality.</param>
        /// <param name="maxEntries">The most requests held at once, those being loaded included; a new key is refused beyond it.</param>
        public ArtLoadQueue(int staleFrames = 1, IEqualityComparer<TKey>? comparer = null, int maxEntries = int.MaxValue)
        {
            this.staleFrames = staleFrames;
            this.maxEntries = maxEntries;
            entries = new Dictionary<TKey, Entry>(comparer);
        }

        /// <summary>Requests, queued or being loaded.</summary>
        public int Count
        {
            get { lock (sync) return entries.Count; }
        }

        /// <summary>Whether <paramref name="key"/> is queued or being loaded.</summary>
        public bool Contains(TKey key)
        {
            lock (sync) return entries.ContainsKey(key);
        }

        /// <summary>Starts a frame: requests that the previous frame did not ask for are dropped. Requests already being loaded stay until <see cref="Complete"/>.</summary>
        public void BeginFrame()
        {
            lock (sync)
            {
                frame++;
                List<TKey>? stale = null;
                foreach (var (key, entry) in entries)
                {
                    if (!entry.InFlight && frame - entry.LastWantedFrame > staleFrames) (stale ??= new List<TKey>()).Add(key);
                }
                if (stale == null) return;
                foreach (var key in stale) entries.Remove(key);
            }
        }

        /// <summary>
        /// Asks for <paramref name="key"/> in this frame. Asking again keeps the request alive and updates its job and priority; its
        /// settle clock keeps running from the first ask of an unbroken run.
        /// </summary>
        /// <param name="settleMs">How long the request must have been asked for without a break before a worker may take it.</param>
        /// <param name="priority">Higher goes first.</param>
        /// <returns>False when the key is new and the queue is full, so nothing was requested; the caller asks again on a later frame.</returns>
        public bool Want(TKey key, TJob job, double nowMs, double settleMs = 0.0, int priority = 0)
        {
            lock (sync)
            {
                if (!entries.TryGetValue(key, out var entry))
                {
                    if (entries.Count >= maxEntries) return false;
                    entries[key] = new Entry { Job = job, Sequence = ++sequence, Priority = priority, WantedSinceMs = nowMs, SettleMs = settleMs, LastWantedFrame = frame };
                    return true;
                }
                // One thing can be drawn twice in a frame (the selected row and the same song's list row); the more
                // urgent ask wins within the frame, and the latest ask wins across frames.
                bool askedThisFrame = entry.LastWantedFrame == frame;
                entry.LastWantedFrame = frame;
                if (entry.InFlight) return true;
                entry.Job = job;
                entry.Priority = askedThisFrame ? Math.Max(entry.Priority, priority) : priority;
                entry.SettleMs = askedThisFrame ? Math.Min(entry.SettleMs, settleMs) : settleMs;
                return true;
            }
        }

        /// <summary>Hands the best request that is ready to a worker, who finishes it with <see cref="Complete"/>; false when none is ready.</summary>
        public bool TryTake(double nowMs, out TKey key, out TJob job)
        {
            lock (sync)
            {
                Entry? best = null;
                TKey bestKey = default!;
                foreach (var (candidate, entry) in entries)
                {
                    if (entry.InFlight || nowMs - entry.WantedSinceMs < entry.SettleMs) continue;
                    if (best == null || entry.Priority > best.Priority || (entry.Priority == best.Priority && entry.Sequence > best.Sequence))
                    {
                        best = entry;
                        bestKey = candidate;
                    }
                }
                if (best == null)
                {
                    key = default!;
                    job = default!;
                    return false;
                }
                best.InFlight = true;
                key = bestKey;
                job = best.Job;
                return true;
            }
        }

        /// <summary>Forgets a request a worker took, finished or not.</summary>
        public void Complete(TKey key)
        {
            lock (sync) entries.Remove(key);
        }

        /// <summary>Forgets every request.</summary>
        public void Clear()
        {
            lock (sync) entries.Clear();
        }
    }
}
