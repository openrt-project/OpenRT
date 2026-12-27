using System;

namespace OpenRT.Accounts
{
    /// <summary>
    /// How many maps an account has downloaded on one day (UTC) and how many a day allows it. Both numbers are the server's, which
    /// can lower the allowance at any time, also below what the account has had already.
    /// </summary>
    public readonly record struct DailyDownloads
    {
        // The page has room for no longer numbers, and a day that allows more limits nobody.
        private const long Most = 999_999_999;

        // Fewer than one in this many left is little.
        private const int FewShare = 20;

        private DailyDownloads(long used, long allowance)
        {
            Used = used;
            Allowance = allowance;
        }

        public long Used { get; }
        public long Allowance { get; }

        /// <summary>When the next day begins and the count starts again: a midnight in UTC, by the server's clock.</summary>
        public DateTimeOffset NextDay { get; init; }

        /// <summary>How many more there are today; never below 0.</summary>
        public long Left => Math.Max(0, Allowance - Used);

        /// <summary>Whether none or under 5 per cent of the day's downloads are left.</summary>
        public bool AreFew => Left == 0 || Left * FewShare < Allowance;

        /// <summary>The day with these numbers; null when no day can have them, or the page has no room for them.</summary>
        public static DailyDownloads? Of(long used, long allowance) =>
            used is >= 0 and <= Most && allowance is >= 0 and <= Most ? new DailyDownloads(used, allowance) : null;
    }

    /// <summary>
    /// The day's downloads of one session: what the server said last, and what it has granted since. It says when the server is
    /// to be asked again, and asks nothing itself. Not safe to use from several threads; <see cref="ServerSession"/> guards it.
    /// </summary>
    internal sealed class DownloadTally
    {
        // After a question that brought no answer while nothing is known.
        private static readonly TimeSpan AgainAfter = TimeSpan.FromMinutes(1);

        private readonly Func<DateTimeOffset> clock;
        private DailyDownloads? known;
        // When the day of the known numbers is over, and when the server is to be asked next; null while a question is out.
        private DateTimeOffset ends;
        // The same moment by the server's clock, which can differ from the one here.
        private DateTimeOffset nextDay;
        private DateTimeOffset? askAt;
        private long granted;

        public DownloadTally(Func<DateTimeOffset> clock) => this.clock = clock;

        /// <summary>The numbers of the running day; null while they are not known.</summary>
        public DailyDownloads? Today => known != null && clock() < ends ? known.Value with { NextDay = nextDay } : null;

        public bool IsDue => askAt is { } at && clock() >= at;

        /// <summary>Forgets the numbers, which were another session's.</summary>
        public void Restart()
        {
            known = null;
            askAt = clock();
        }

        /// <summary>Notes that the server is being asked. Returns what <see cref="Told"/> is to be given with the answer.</summary>
        public long Asked()
        {
            askAt = null;
            return granted;
        }

        /// <param name="told">What the server says; null when it gives no numbers that can be used.</param>
        /// <param name="serverTime">The time of the answer by the server's clock, which its day goes by.</param>
        /// <param name="grantedBefore">What <see cref="Asked"/> returned for this question.</param>
        public void Told(DailyDownloads? told, DateTimeOffset? serverTime, long grantedBefore)
        {
            var now = clock();
            if (told is { } day)
            {
                // A download granted while the question was out may or may not be in the answer. The own count tells which,
                // as far as the answer leaves it open.
                long most = day.Used + granted - grantedBefore;
                told = DailyDownloads.Of(Today is { } mine ? Math.Clamp(mine.Used, day.Used, most) : most, day.Allowance);
            }
            known = told;
            // The rest of the day is measured by the server's clock, so that a wrong one here changes nothing.
            var there = (serverTime ?? now).UtcDateTime;
            nextDay = new DateTimeOffset(there.Date.AddDays(1), TimeSpan.Zero);
            ends = now + (nextDay - there);
            askAt = ends;
        }

        /// <summary>The question brought no answer; what was known of the day still holds.</summary>
        public void Unanswered() => askAt = Today != null ? ends : clock() + AgainAfter;

        /// <summary>The server has given out the files of a version, which it counts each time.</summary>
        public void Granted()
        {
            granted++;
            if (Today is not { } day) return;
            if (day.Left > 0)
            {
                known = DailyDownloads.Of(day.Used + 1, day.Allowance);
                return;
            }
            // More than the known day allows: the allowance has been raised.
            known = null;
            askAt = clock();
        }

        /// <summary>The server has refused a download because the day's are used up.</summary>
        /// <param name="nextDayIn">How long until the next day begins; null when it did not say.</param>
        public void UsedUp(TimeSpan? nextDayIn)
        {
            if (Today is not { } day) return;
            known = DailyDownloads.Of(Math.Max(day.Used, day.Allowance), day.Allowance);
            if (nextDayIn is not { } wait) return;
            ends = clock() + wait;
            if (askAt != null) askAt = ends;
        }
    }
}
