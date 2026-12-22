using System;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// A numeric condition with an optional lower and upper bound. Each bound is inclusive or exclusive,
    /// and <see cref="Invert"/> turns the condition into its complement (used for <c>!=</c>).
    /// A range with neither bound set accepts every value.
    /// </summary>
    public readonly struct OptionalRange<T> where T : struct, IComparable<T>
    {
        public OptionalRange(T? min, T? max, bool isLowerInclusive, bool isUpperInclusive, bool invert = false)
        {
            Min = min;
            Max = max;
            IsLowerInclusive = isLowerInclusive;
            IsUpperInclusive = isUpperInclusive;
            Invert = invert;
        }

        public T? Min { get; }
        public T? Max { get; }
        public bool IsLowerInclusive { get; }
        public bool IsUpperInclusive { get; }

        /// <summary>When true, <see cref="IsInRange"/> accepts exactly the values the bounds reject.</summary>
        public bool Invert { get; }

        public bool HasFilter => Min.HasValue || Max.HasValue;

        public bool IsInRange(T value)
        {
            bool inside = true;

            if (Min.HasValue)
            {
                int comparison = value.CompareTo(Min.Value);
                inside = comparison > 0 || (comparison == 0 && IsLowerInclusive);
            }

            if (inside && Max.HasValue)
            {
                int comparison = value.CompareTo(Max.Value);
                inside = comparison < 0 || (comparison == 0 && IsUpperInclusive);
            }

            return inside != Invert;
        }
    }
}
