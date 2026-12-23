using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.UI.Screens
{
    /// <summary>What the library knows of a played chart at the speed it was played.</summary>
    public sealed record ProfileChartInfo(string Title, string Level, double? Difficulty);

    /// <summary>One saved play of the mode shown.</summary>
    public sealed record ProfilePlay
    {
        public long Id { get; init; }
        public string ChartHash { get; init; } = "";
        public string Title { get; init; } = "";
        public string Level { get; init; } = "";

        /// <summary>The chart's difficulty at the speed played, or null when the library does not rate it.</summary>
        public double? Difficulty { get; init; }

        public string Grade { get; init; } = "";
        public double Accuracy { get; init; }
        public long AccuracyE5 { get; init; }
        public long Score { get; init; }

        /// <summary>The play's stored rating, or null when it has none.</summary>
        public double? Rating { get; init; }

        public double Rate { get; init; } = 1.0;
        public string Mods { get; init; } = "";
        public DateTime PlayedUtc { get; init; }
        public string ReplayPath { get; init; } = "";

        /// <summary>What makes two plays plays of one chart.</summary>
        public string ChartKey => ChartHash.Length > 0 ? ChartHash : ReplayPath;
    }

    /// <summary>How far back the graphs look, in days; 0 is all time.</summary>
    public enum ProfilePeriod
    {
        Month = 30,
        Quarter = 90,
        Year = 365,
        All = 0
    }

    /// <summary>What narrows the plays the graphs and lists are made from.</summary>
    public readonly record struct ProfileFilter(ProfilePeriod Period);

    /// <summary>One point of the graph over time.</summary>
    public readonly record struct ProfilePoint(DateOnly Day, double Value);

    /// <summary>One play in the graph of accuracy by difficulty.</summary>
    /// <param name="Counts">Whether the play is one of those the rating is made of.</param>
    public readonly record struct ProfileDot(ProfilePlay Play, double Difficulty, double Accuracy, bool Counts);

    /// <summary>What the graphs show, worked out from the plays of one mode.</summary>
    public sealed record ProfileInsights
    {
        /// <summary>How many of the best charts the rating is the average of.</summary>
        public const int RatedCharts = ProfileSummaryService.TopPlayLimit;

        /// <summary>The most points the graph over time draws.</summary>
        public const int MaxPoints = 90;

        private const int DotColumns = 160, DotRows = 90;
        private const int DeltaDays = 30;

        public static ProfileInsights Empty { get; } = new();

        /// <summary>The rating after each day shown.</summary>
        public IReadOnlyList<ProfilePoint> Rating { get; init; } = Array.Empty<ProfilePoint>();

        /// <summary>How the rating moved in the last 30 days, or null without a rating then or now.</summary>
        public double? RatingChange { get; init; }

        /// <summary>The plays by difficulty, thinned where they would cover one another, easiest first.</summary>
        public IReadOnlyList<ProfileDot> Dots { get; init; } = Array.Empty<ProfileDot>();

        /// <summary>Works out what the graphs show. <paramref name="plays"/> are in the order they were played.</summary>
        public static ProfileInsights Build(IReadOnlyList<ProfilePlay> plays, ProfileFilter filter, DateOnly today, TimeZoneInfo zone)
        {
            ArgumentNullException.ThrowIfNull(plays);
            ArgumentNullException.ThrowIfNull(zone);
            if (plays.Count == 0) return Empty;

            var days = new DateOnly[plays.Count];
            for (int i = 0; i < plays.Count; i++) days[i] = DayOf(plays[i].PlayedUtc, zone);
            var from = filter.Period == ProfilePeriod.All ? days[0] : today.AddDays(1 - (int)filter.Period);

            var daily = RatingByDay(plays, days);
            var counting = CountingPlays(plays);
            var inPeriod = new List<ProfilePlay>();
            for (int i = 0; i < plays.Count; i++)
            {
                if (days[i] >= from) inPeriod.Add(plays[i]);
            }

            double? now = ValueAt(daily, today), then = ValueAt(daily, today.AddDays(-DeltaDays));
            return new ProfileInsights
            {
                Rating = Series(daily, from, today),
                RatingChange = now is double latest && then is double earlier ? latest - earlier : null,
                Dots = DotsOf(inPeriod, counting)
            };
        }

        public static DateOnly DayOf(DateTime utc, TimeZoneInfo zone) =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

        // The order the best plays are ranked in; the same as the top plays query's.
        private static int Compare(ProfilePlay a, ProfilePlay b)
        {
            int by = (a.Rating ?? -1.0).CompareTo(b.Rating ?? -1.0);
            if (by == 0) by = a.AccuracyE5.CompareTo(b.AccuracyE5);
            if (by == 0) by = a.Score.CompareTo(b.Score);
            if (by == 0) by = a.PlayedUtc.CompareTo(b.PlayedUtc);
            return by != 0 ? by : a.Id.CompareTo(b.Id);
        }

        /// <summary>The best play of every chart, best first.</summary>
        public static List<ProfilePlay> BestPerChart(IReadOnlyList<ProfilePlay> plays)
        {
            var best = new Dictionary<string, ProfilePlay>(StringComparer.Ordinal);
            foreach (var play in plays)
            {
                if (!best.TryGetValue(play.ChartKey, out var other) || Compare(play, other) > 0) best[play.ChartKey] = play;
            }
            var list = best.Values.ToList();
            list.Sort((a, b) => Compare(b, a));
            return list;
        }

        private static HashSet<long> CountingPlays(IReadOnlyList<ProfilePlay> plays) =>
            BestPerChart(plays).Take(RatedCharts).Where(p => p.Rating != null).Select(p => p.Id).ToHashSet();

        // The rating after each day with a rated play. A chart's best only ever rises, so the best charts are kept as the
        // plays come instead of being sorted again for every day.
        private static List<ProfilePoint> RatingByDay(IReadOnlyList<ProfilePlay> plays, DateOnly[] days)
        {
            var result = new List<ProfilePoint>();
            var best = new Dictionary<string, double>(StringComparer.Ordinal);
            var top = new List<(string Key, double Rating)>(RatedCharts);
            for (int i = 0; i < plays.Count; i++)
            {
                var play = plays[i];
                if (play.Rating is double rating && (!best.TryGetValue(play.ChartKey, out double before) || rating > before))
                {
                    best[play.ChartKey] = rating;
                    int at = top.FindIndex(t => t.Key == play.ChartKey);
                    if (at >= 0) top[at] = (play.ChartKey, rating);
                    else if (top.Count < RatedCharts) top.Add((play.ChartKey, rating));
                    else
                    {
                        int lowest = 0;
                        for (int j = 1; j < top.Count; j++)
                        {
                            if (top[j].Rating < top[lowest].Rating) lowest = j;
                        }
                        if (rating > top[lowest].Rating) top[lowest] = (play.ChartKey, rating);
                    }
                }
                bool dayEnds = i == plays.Count - 1 || days[i + 1] != days[i];
                if (!dayEnds || top.Count == 0) continue;
                double sum = 0.0;
                foreach (var entry in top) sum += entry.Rating;
                result.Add(new ProfilePoint(days[i], sum / top.Count));
            }
            return result;
        }

        private static double? ValueAt(List<ProfilePoint> daily, DateOnly day)
        {
            double? value = null;
            foreach (var point in daily)
            {
                if (point.Day > day) break;
                value = point.Value;
            }
            return value;
        }

        // Evenly spaced days of the period, each with the rating as it stood then; days before the first rating are left out.
        private static List<ProfilePoint> Series(List<ProfilePoint> daily, DateOnly from, DateOnly to)
        {
            var result = new List<ProfilePoint>();
            if (daily.Count == 0) return result;
            if (daily[0].Day > from) from = daily[0].Day;
            int span = to.DayNumber - from.DayNumber;
            if (span < 0) return result;
            int steps = Math.Min(span, MaxPoints - 1);
            int next = 0;
            double value = daily[0].Value;
            for (int i = 0; i <= steps; i++)
            {
                var day = steps == 0 ? to : from.AddDays((int)Math.Round((double)span * i / steps));
                while (next < daily.Count && daily[next].Day <= day) value = daily[next++].Value;
                result.Add(new ProfilePoint(day, value));
            }
            return result;
        }

        private static List<ProfileDot> DotsOf(List<ProfilePlay> plays, HashSet<long> counting)
        {
            var rated = plays.Where(p => p.Difficulty is double d && double.IsFinite(d)).ToList();
            if (rated.Count == 0) return new List<ProfileDot>();
            double left = rated.Min(p => p.Difficulty!.Value), right = rated.Max(p => p.Difficulty!.Value);
            double low = rated.Min(p => p.Accuracy);
            var cells = new Dictionary<(int, int), ProfileDot>();
            foreach (var play in rated)
            {
                double difficulty = play.Difficulty!.Value;
                var cell = ((int)((difficulty - left) / Math.Max(1e-9, right - left) * DotColumns),
                    (int)((play.Accuracy - low) / Math.Max(1e-9, 100.0 - low) * DotRows));
                bool counts = counting.Contains(play.Id);
                if (!cells.TryGetValue(cell, out var shown) || counts && !shown.Counts)
                    cells[cell] = new ProfileDot(play, difficulty, play.Accuracy, counts);
            }
            return cells.Values.OrderBy(d => d.Difficulty).ThenBy(d => d.Accuracy).ThenBy(d => d.Play.Id).ToList();
        }
    }
}
