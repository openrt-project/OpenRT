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

    /// <summary>How the question for the files of a map ended, which the server counts as a download when it gives them.</summary>
    internal enum FilesAnswer
    {
        /// <summary>No answer that says it, so only the server knows whether it has counted a download.</summary>
        Lost,
        Given,

        /// <summary>The downloads of the day are used up.</summary>
        UsedUp,

        /// <summary>None were given for another reason.</summary>
        NotGiven
    }

    /// <summary>
    /// The day's downloads of one session: what the server said last, and what it has given since. Where answers cross, an answer
    /// is lost or one contradicts another, only the server can know the number: it is then asked again, and until it has answered
    /// no more are shown than can be left. This says when the server is to be asked, and asks nothing itself. Not safe to use
    /// from several threads; <see cref="ServerSession"/> guards it.
    /// </summary>
    internal sealed class DownloadTally
    {
        // How long a server that gave no answer is left alone, whatever happens meanwhile.
        private static readonly TimeSpan AgainAfter = TimeSpan.FromMinutes(1);

        private readonly Func<DateTimeOffset> clock;
        private DailyDownloads? known;
        // Whether the known number, or the lack of one, waits for the server to put it right.
        private bool unsure;
        // When the day of the known numbers is over, by the clock here.
        private DateTimeOffset ends;
        // The same moment by the server's clock, which can differ from the one here.
        private DateTimeOffset nextDay;
        // When the server is to be asked next; null while a question is out.
        private DateTimeOffset? askAt;
        // Not before this, after a question without an answer.
        private DateTimeOffset notBefore;
        // When the day is over on which a download was refused because it is used up, by the clock here.
        private DateTimeOffset refusedUntil;
        // Questions for the files of a map that have no answer yet.
        private int filesOut;
        // What has happened since the question that is out: whether one for files was or is on its way beside it, how many of
        // those may have been counted, and whether one was refused because the day is used up.
        private bool crossed;
        private long given;
        private bool refused;

        public DownloadTally(Func<DateTimeOffset> clock) => this.clock = clock;

        /// <summary>The numbers of the running day; null while they are not known.</summary>
        public DailyDownloads? Today => known != null && clock() < ends ? known.Value with { NextDay = nextDay } : null;

        /// <summary>
        /// Whether the server has refused this session a download on the running day because the day's are used up, and has not
        /// told of any left since.
        /// </summary>
        public bool IsRefused => clock() < refusedUntil;

        // A question beside one for files would leave the number as unsure as it is.
        public bool IsDue => askAt is { } at && clock() is var now && now >= at && now >= notBefore && !(unsure && filesOut > 0);

        /// <summary>Forgets everything, which was another session's.</summary>
        public void Restart()
        {
            known = null;
            unsure = false;
            refusedUntil = default;
            filesOut = 0;
            askAt = clock();
            notBefore = default;
        }

        /// <summary>Notes that the server is being asked for the numbers.</summary>
        public void Asked()
        {
            askAt = null;
            crossed = filesOut > 0;
            given = 0;
            refused = false;
        }

        /// <param name="told">What the server says; null when it gives no numbers that can be used.</param>
        /// <param name="serverTime">The time of the answer by the server's clock, which its day goes by.</param>
        public void Told(DailyDownloads? told, DateTimeOffset? serverTime)
        {
            var now = clock();
            unsure = told != null && (crossed || filesOut > 0);
            // What was given beside the question may be in the answer already or not, but was within what the day allows.
            known = told is { } day
                ? DailyDownloads.Of(Math.Max(day.Used, Math.Min(day.Used + given, day.Allowance)), day.Allowance)
                : null;
            // An answer that still has some left can be older than the refusal, and brings nothing back.
            if (refused && known is { Left: > 0 }) known = null;
            if (known is { Left: > 0 }) refusedUntil = default;
            (nextDay, var rest) = DayOf(serverTime, now);
            ends = now + rest;
            askAt = unsure ? now : ends;
            notBefore = default;
        }

        /// <summary>The question brought no answer; what was known of the day still holds.</summary>
        public void Unanswered()
        {
            var now = clock();
            askAt = Today != null && !unsure ? ends : now;
            notBefore = now + AgainAfter;
        }

        /// <summary>Notes that the server is being asked for the files of a map; <see cref="FilesAnswered"/> follows in any case.</summary>
        public void FilesAsked() => filesOut++;

        /// <param name="serverTime">The time of the answer by the server's clock; null when it is not known.</param>
        public void FilesAnswered(FilesAnswer answer, DateTimeOffset? serverTime)
        {
            filesOut--;
            if (answer == FilesAnswer.NotGiven) return;
            crossed = true;
            if (answer == FilesAnswer.UsedUp)
            {
                refused = true;
                var now = clock();
                var (over, rest) = DayOf(serverTime, now);
                // A refusal that was long on its way can be of a day that is over, and says nothing of the running one.
                if (over > nextDay || (over == nextDay && now < ends)) refusedUntil = now + rest;
                // Another computer has had the rest, or the allowance has been lowered.
                if (Today is { Left: > 0 }) Doubt(null);
                return;
            }
            given++;
            if (Today is not { } day) return;
            if (day.Left > 0) known = DailyDownloads.Of(day.Used + 1, day.Allowance);
            if (answer == FilesAnswer.Lost) Doubt(known);
            // More than the known day allows: the allowance has been raised.
            else if (day.Left == 0) Doubt(null);
        }

        private void Doubt(DailyDownloads? shown)
        {
            known = shown;
            unsure = true;
            // The answer to a question that is out may be older; it calls for another one itself.
            if (askAt != null) askAt = clock();
        }

        // When the day of an answer is over by the server's clock, and how long that was away. The rest of the day is measured by
        // the server's clock, so that a wrong one here changes nothing.
        private static (DateTimeOffset Over, TimeSpan Remaining) DayOf(DateTimeOffset? serverTime, DateTimeOffset now)
        {
            // A date without a next day can only be wrong.
            var there = (serverTime is { } said && said.UtcDateTime.Date < DateTime.MaxValue.Date ? said : now).UtcDateTime;
            var over = new DateTimeOffset(there.Date.AddDays(1), TimeSpan.Zero);
            return (over, over - there);
        }
    }
}
