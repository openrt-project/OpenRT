using System.Collections.Generic;

namespace OpenRT.Rating.Skills
{
    /// <summary>
    /// A skill's section peaks, stored as runs of equal values. A gap between notes closes one 400 ms section after
    /// another with the same strain, so a chart whose notes are far apart produces long runs of one value; keeping them as
    /// (value, count) makes memory follow the number of notes instead of the span of the chart.
    /// </summary>
    internal sealed class PeakRuns
    {
        private readonly List<(double Value, long Count)> runs = new();

        /// <summary>Appends <paramref name="count"/> peaks of <paramref name="value"/>; a count of zero appends nothing.</summary>
        public void Add(double value, long count)
        {
            if (count <= 0) return;
            if (runs.Count > 0 && runs[^1].Value == value)
                runs[^1] = (value, runs[^1].Count + count);
            else
                runs.Add((value, count));
        }

        /// <summary>
        /// The runs from the hardest peak down. Equal values from separate runs end up next to each other, so expanding
        /// each run in this order yields the peaks in the same order as sorting every peak.
        /// </summary>
        public (double Value, long Count)[] Descending()
        {
            var sorted = runs.ToArray();
            System.Array.Sort(sorted, (a, b) => b.Value.CompareTo(a.Value));
            return sorted;
        }
    }
}
