using System;
using System.Collections.Generic;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Tracks which art areas showed their placeholder and fades it off each one when the art arrives. An area is a cache key
    /// (the picture at one size), so a row's thumbnail and the large cover of the same song fade on their own clocks. Art that
    /// was ready the first time its area was drawn never enters the tracker and is drawn directly, without a flash. Not
    /// thread-safe: the caller locks.
    /// </summary>
    public sealed class ArtHandOver
    {
        private struct Entry
        {
            // NaN until the art is first seen ready; the fade runs from that moment.
            public double ArrivedSeconds;
            public long LastFrame;
        }

        private readonly Dictionary<string, Entry> waiting = new();

        /// <summary>Areas whose placeholder is showing or fading.</summary>
        public int Count => waiting.Count;

        /// <summary>The placeholder of <paramref name="key"/> was drawn in <paramref name="frame"/>, so its art is awaited.</summary>
        public void Waiting(string key, long frame)
        {
            // Art that left the cache while its placeholder was fading is awaited again, and fades afresh on its next arrival.
            waiting[key] = new Entry { ArrivedSeconds = double.NaN, LastFrame = frame };
        }

        /// <summary>The art of <paramref name="key"/> turned out to be missing, so there is nothing to hand over to.</summary>
        public void Forget(string key) => waiting.Remove(key);

        /// <summary>
        /// The opacity of the placeholder over the art of <paramref name="key"/>, which is ready in <paramref name="frame"/> at
        /// <paramref name="seconds"/>: 0 for an area that never showed its placeholder or whose fade is over.
        /// </summary>
        public float Arrived(string key, double seconds, long frame)
        {
            if (!waiting.TryGetValue(key, out var entry)) return 0f;
            // A clock held behind the arrival (snapshots) starts the fade now rather than freezing it at full cover.
            double arrived = double.IsNaN(entry.ArrivedSeconds) || entry.ArrivedSeconds > seconds ? seconds : entry.ArrivedSeconds;
            float opacity = ArtPlaceholder.HandOverOpacity(seconds - arrived);
            if (opacity <= 0f)
            {
                waiting.Remove(key);
                return 0f;
            }
            waiting[key] = new Entry { ArrivedSeconds = arrived, LastFrame = frame };
            return opacity;
        }

        /// <summary>
        /// Drops the areas not drawn in the frame before <paramref name="frame"/>: a row scrolled away has no fade to finish, and
        /// shows its art directly when it returns.
        /// </summary>
        public void Prune(long frame)
        {
            if (waiting.Count == 0) return;
            List<string>? stale = null;
            foreach (var (key, entry) in waiting)
            {
                if (entry.LastFrame < frame - 1) (stale ??= new List<string>()).Add(key);
            }
            if (stale == null) return;
            foreach (var key in stale) waiting.Remove(key);
        }
    }
}
