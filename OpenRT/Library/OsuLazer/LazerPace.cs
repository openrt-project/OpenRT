using System;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// When osu!'s database is read again, for one of the reasons to read it: after a change, once osu! is quiet, and after a try
    /// that failed also without a change. It never looks at the disk or the clock itself.
    /// </summary>
    internal sealed class LazerPace
    {
        // osu! saves many times while it brings in songs. A reading in between would be out of date at once.
        internal static readonly TimeSpan LongestWaitForQuiet = TimeSpan.FromSeconds(10);

        // After a reading at least this many times what it took, so that a large library in constant change costs little.
        internal const int RestFactor = 4;

        // A library that was busy is tried again soon. The cause of one that could not be read may be this computer, such as a
        // full drive, so it is tried again without a change too, each time after twice as long.
        internal static readonly TimeSpan AfterBusy = TimeSpan.FromSeconds(5);
        internal static readonly TimeSpan AfterUnreadable = TimeSpan.FromMinutes(1);
        internal static readonly TimeSpan LongestAfterUnreadable = TimeSpan.FromMinutes(16);

        private LazerMark? read;
        private LazerOutcome? outcome;
        private LazerMark? seen;
        private TimeSpan? changedAt;
        private TimeSpan restUntil;
        private TimeSpan? tryAgainAt;
        private TimeSpan tryAgainAfter = AfterUnreadable;

        /// <summary>Whether to read now that the database has <paramref name="state"/>. Ask at every look, or quiet is not noticed.</summary>
        public bool IsDue(LazerMark state, TimeSpan now)
        {
            bool tryAgain = now >= tryAgainAt;
            if (state == read && !tryAgain)
            {
                changedAt = null;
                return false;
            }
            if (state != read)
            {
                bool quiet = state == seen;
                seen = state;
                changedAt ??= now;
                if (!quiet && now - changedAt < LongestWaitForQuiet) return false;
            }
            return now >= restUntil;
        }

        /// <summary>Notes a try that has ended, whoever made it.</summary>
        /// <param name="state">What it read, or where the database was when it failed.</param>
        public void Ended(LazerMark? state, LazerOutcome how, TimeSpan now)
        {
            if (how == LazerOutcome.Unreadable && outcome == LazerOutcome.Unreadable)
                tryAgainAfter = tryAgainAfter * 2 < LongestAfterUnreadable ? tryAgainAfter * 2 : LongestAfterUnreadable;
            else tryAgainAfter = AfterUnreadable;
            tryAgainAt = how switch
            {
                LazerOutcome.Busy => now + AfterBusy,
                LazerOutcome.Unreadable => now + tryAgainAfter,
                _ => null
            };
            read = state;
            outcome = how;
            changedAt = null;
        }

        /// <summary>Rests after work on this computer that began at <paramref name="began"/> and has just ended, however it went.</summary>
        public void Rest(TimeSpan began, TimeSpan now) => restUntil = now + RestFactor * (now - began);
    }
}
