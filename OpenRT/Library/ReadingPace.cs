using System;
using System.Collections.Generic;

namespace OpenRT.Library
{
    /// <summary>
    /// How long reading the rest of the songs will take, from how fast they were read lately. It says nothing until it has
    /// watched for a while, and nothing while the pace changes too much for a number to be worth showing.
    /// </summary>
    internal sealed class ReadingPace
    {
        private const double WindowMs = 20_000;
        private const double EnoughMs = 8_000;
        private const double SampleEveryMs = 500;
        private const double MostDifference = 0.25;

        private readonly Queue<(double Time, int Done)> samples = new();
        private (double Time, int Done) last;

        /// <summary>Notes that <paramref name="done"/> songs had been read at <paramref name="nowMs"/>.</summary>
        public void Note(double nowMs, int done)
        {
            if (samples.Count > 0 && nowMs - last.Time < SampleEveryMs) return;
            last = (nowMs, done);
            samples.Enqueue(last);
            while (nowMs - samples.Peek().Time > WindowMs) samples.Dequeue();
        }

        /// <summary>
        /// The whole minutes it takes to read <paramref name="remaining"/> more songs, rounded up; null while that cannot
        /// be said, and for less than a minute.
        /// </summary>
        public int? MinutesLeft(int remaining)
        {
            if (samples.Count < 3 || remaining <= 0) return null;
            var first = samples.Peek();
            double watched = last.Time - first.Time;
            if (watched < EnoughMs) return null;

            double half = first.Time + watched / 2.0;
            var middle = first;
            foreach (var sample in samples)
            {
                if (sample.Time > half) break;
                middle = sample;
            }
            double early = Rate(first, middle), late = Rate(middle, last), whole = Rate(first, last);
            if (whole <= 0 || Math.Abs(early - late) > MostDifference * whole) return null;

            double milliseconds = remaining / whole;
            return milliseconds < 60_000 ? null : (int)Math.Ceiling(milliseconds / 60_000);
        }

        private static double Rate((double Time, int Done) from, (double Time, int Done) to) =>
            to.Time > from.Time ? (to.Done - from.Done) / (to.Time - from.Time) : 0.0;
    }
}
