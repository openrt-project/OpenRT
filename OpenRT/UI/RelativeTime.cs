using System;
using System.Globalization;

namespace OpenRT
{
    /// <summary>
    /// How long ago a saved play was made, in words, for score cards and results. It lives beside the screens: storage keeps
    /// the time of a play and no words.
    /// </summary>
    public static class RelativeTime
    {
        private const string CompactUtcFormat = "yyyyMMdd'T'HHmmss'Z'";
        private const DateTimeStyles UtcStyles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;

        /// <summary>Formats <paramref name="playedAtUtc"/> relative to <see cref="DateTimeOffset.UtcNow"/>.</summary>
        public static string Format(string? playedAtUtc) => Format(playedAtUtc, DateTimeOffset.UtcNow);

        /// <summary>
        /// Formats an ISO-8601 UTC timestamp relative to <paramref name="nowUtc"/> in the words in use (seconds, minutes,
        /// hours, one day or days ago, or <c>yyyy-MM-dd</c>), saying that the date is missing when it cannot be read.
        /// </summary>
        public static string Format(string? playedAtUtc, DateTimeOffset nowUtc)
        {
            if (!TryRead(playedAtUtc, out DateTimeOffset playedUtc))
                return Texts.Common.DateMissing();

            TimeSpan elapsed = nowUtc.ToUniversalTime() - playedUtc;
            if (elapsed < TimeSpan.FromSeconds(60))
                return Texts.Common.AgeSeconds();
            if (elapsed < TimeSpan.FromMinutes(60))
                return Texts.Common.AgeMinutes((int)elapsed.TotalMinutes);
            if (elapsed < TimeSpan.FromHours(24))
                return Texts.Common.AgeHours((int)elapsed.TotalHours);
            if (elapsed < TimeSpan.FromDays(2))
                return Texts.Common.AgeOneDay();
            if (elapsed < TimeSpan.FromDays(7))
                return Texts.Common.AgeDays((int)elapsed.TotalDays);

            return playedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The sentence of the results about when a play was made, with its age counted to <paramref name="nowUtc"/>. It is
        /// chosen by the time since the play and not by the words of the age, which a language may give two ages alike.
        /// </summary>
        public static string PlayedSentence(string? playedAtUtc, DateTimeOffset nowUtc)
        {
            if (!TryRead(playedAtUtc, out DateTimeOffset playedUtc))
                return Texts.Results.FinishedUndated();

            TimeSpan elapsed = nowUtc.ToUniversalTime() - playedUtc;
            if (elapsed < TimeSpan.FromSeconds(60))
                return Texts.Results.FinishedNow();
            if (elapsed >= TimeSpan.FromHours(24) && elapsed < TimeSpan.FromDays(2))
                return Texts.Results.FinishedDayBefore();
            return Texts.Results.FinishedEarlier(Format(playedAtUtc, nowUtc));
        }

        private static bool TryRead(string? playedAtUtc, out DateTimeOffset playedUtc)
        {
            playedUtc = default;
            if (string.IsNullOrWhiteSpace(playedAtUtc))
                return false;

            string trimmed = playedAtUtc.Trim();
            return DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, UtcStyles, out playedUtc)
                || DateTimeOffset.TryParseExact(trimmed, CompactUtcFormat, CultureInfo.InvariantCulture, UtcStyles, out playedUtc);
        }
    }
}
