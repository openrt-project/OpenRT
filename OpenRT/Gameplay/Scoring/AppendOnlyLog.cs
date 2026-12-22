using System;
using System.Collections.Generic;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// A list that only grows, and hands out its first entries as a read-only view without copying them. A view keeps
    /// its length and its values after later appends: an entry is never written again once added, and growing moves the
    /// log to a new array and leaves the old one to the views that hold it. A holder reads a view and never casts it to
    /// write. Appends come from one thread.
    /// </summary>
    internal sealed class AppendOnlyLog<T>
    {
        private const int InitialCapacity = 16;

        private T[] items = Array.Empty<T>();

        public int Count { get; private set; }

        public T this[int index] => AsSpan()[index];

        /// <summary>Adds <paramref name="item"/> after the last entry.</summary>
        public void Add(T item)
        {
            if (Count == items.Length)
            {
                var grown = new T[Math.Max(InitialCapacity, checked(items.Length * 2))];
                Array.Copy(items, grown, Count);
                items = grown;
            }

            items[Count] = item;
            Count++;
        }

        /// <summary>The entries so far, for reading before the next append.</summary>
        public ReadOnlySpan<T> AsSpan() => new(items, 0, Count);

        /// <summary>The entries so far as a view that stays as it is; its cost does not depend on <see cref="Count"/>.</summary>
        public IReadOnlyList<T> Snapshot() => Count == 0 ? Array.Empty<T>() : new ArraySegment<T>(items, 0, Count);
    }
}
