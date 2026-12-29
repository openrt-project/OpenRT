using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Localization;

namespace OpenRT.UI.Screens
{
    /// <summary>What the library knows of a played chart at the speed it was played.</summary>
    /// <param name="OtherSpeed">Whether the speed played is one charts are not rated at, so there is no difficulty for it.</param>
    /// <param name="IsEarlierReading">Whether the library holds the same source chart under a newer reading's notes identity.</param>
    public sealed record ProfileChartInfo(string Title, string Level, double? Difficulty, double? LengthSeconds = null, bool OtherSpeed = false, bool IsEarlierReading = false);

    /// <summary>One saved play of the mode shown.</summary>
    public sealed record ProfilePlay
    {
        public long Id { get; init; }
        public string ChartHash { get; init; } = "";

        /// <summary>
        /// The name of the difficulty as the play stores it, or null when it stores none. Charts with the same notes share
        /// <see cref="ChartHash"/>, and this name says which of them was played.
        /// </summary>
        public string? ChartName { get; init; }

        private readonly string title = "";

        /// <summary>The song's name, or the words for a play that carries none, chosen as it is read.</summary>
        public string Title { get => title.Length > 0 ? title : Texts.Profile.ChartNameless(); init => title = value; }

        public string Level { get; init; } = "";

        /// <summary>The chart's difficulty at the speed played, or null when the library does not rate it.</summary>
        public double? Difficulty { get; init; }

        /// <summary>Whether the play has no difficulty because of the speed it was played at.</summary>
        public bool OtherSpeed { get; init; }

        /// <summary>The grade as played, or "-" while the play has no result at R7.</summary>
        public string Grade { get; init; } = "";
        /// <summary>The accuracy as played, or null while the play has no result at R7.</summary>
        public double? Accuracy { get; init; }

        /// <summary>The accuracy at R7, which averages, bests, graphs and ranking use; null while the play has none.</summary>
        public double? R7Accuracy { get; init; }

        public long R7AccuracyE5 { get; init; }

        /// <summary>The misses at R7, which full combos are counted by.</summary>
        public int? R7Misses { get; init; }

        /// <summary>Whether the play has been judged at R7.</summary>
        public bool Judged => R7Accuracy != null;

        /// <summary>The rules it was played with, as song select names them ("R9", "J4", "OD 8"), or null.</summary>
        public TextBuilt<string>? Rules { get; init; }
        public long Score { get; init; }

        /// <summary>The play's stored rating, or null when it has none.</summary>
        public double? Rating { get; init; }

        /// <summary>The misses as played, or null while the play has no result at R7.</summary>
        public int? Misses { get; init; }

        /// <summary>The average timing error in milliseconds, negative when early, or null when the play has none saved.</summary>
        public double? TimingMs { get; init; }

        /// <summary>How long the play took, or null when the library no longer has the chart.</summary>
        public double? Seconds { get; init; }

        public double Rate { get; init; } = 1.0;
        /// <summary>The mods as their chips read, in the words in use; empty for a play without any.</summary>
        public TextBuilt<string> Mods { get; init; } = new(static () => "");

        /// <summary>When the play was made, or <see cref="DateTime.MinValue"/> when the saved date cannot be read.</summary>
        public DateTime PlayedUtc { get; init; }
        public string ReplayPath { get; init; } = "";

        /// <summary>Whether the results of this play offer to watch its replay.</summary>
        public bool CanWatch { get; init; }

        /// <summary>Whether the library holds the play's source chart under a newer reading's notes identity.</summary>
        public bool IsEarlierReading { get; init; }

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

    /// <summary>What narrows the plays the graphs and the list are made from; null is any.</summary>
    /// <param name="Mods">The mods of the plays to keep; an empty text is a play without any.</param>
    public readonly record struct ProfileFilter(ProfilePeriod Period, string? Grade = null, int? RatePermille = null, TextBuilt<string>? Mods = null)
    {
        public bool Narrows => Grade != null || RatePermille != null || Mods != null;

        /// <summary>Whether the play passes everything but the period.</summary>
        public bool Matches(ProfilePlay play) =>
            (Grade == null || play.Grade == Grade)
            && (RatePermille == null || PermilleOf(play.Rate) == RatePermille)
            && (Mods == null || play.Mods.Value == Mods.Value);

        public static int PermilleOf(double rate) => (int)Math.Round(rate * 1000.0);
    }

    /// <summary>What the list of plays is ordered by.</summary>
    public enum ProfileSort
    {
        Grade,
        Title,
        Difficulty,
        Speed,
        Accuracy,
        Misses,
        Timing,
        Rating,
        Date
    }

    /// <summary>How the list of plays is ordered and searched.</summary>
    public readonly record struct ProfileListing(ProfileSort Sort, bool Ascending, bool BestOnly, string Query)
    {
        public static ProfileListing Default { get; } = new(ProfileSort.Rating, false, true, "");
    }


    /// <summary>What the graph over time shows.</summary>
    public enum ProfileMeasure
    {
        Rating,
        Accuracy,
        Timing,
        Plays
    }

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
        internal const int DeltaDays = 30;
        private const int MaxBars = 120;

        public static ProfileInsights Empty { get; } = new();

        public ProfileMeasure Measure { get; init; }

        /// <summary>
        /// The graph over time: the rating after each day, or for each week the average accuracy, the average timing or the
        /// number of plays.
        /// </summary>
        public IReadOnlyList<ProfilePoint> Over { get; init; } = Array.Empty<ProfilePoint>();

        /// <summary>How many weeks one point of a weekly graph stands for.</summary>
        public int Weeks { get; init; } = 1;

        /// <summary>How many plays each day had.</summary>
        public IReadOnlyDictionary<DateOnly, int> Days { get; init; } = new Dictionary<DateOnly, int>();

        /// <summary>The day the graphs are looked at from.</summary>
        public DateOnly Today { get; init; }

        public int FullCombos { get; init; }

        /// <summary>The time the plays took, from the charts the library still has, or null when it has none of them.</summary>
        public double? SecondsPlayed { get; init; }

        /// <summary>The time zone days are counted in.</summary>
        public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Utc;

        /// <summary>The best play of every chart among those of the period and the filters, best first.</summary>
        public IReadOnlyList<ProfilePlay> Top { get; init; } = Array.Empty<ProfilePlay>();

        /// <summary>The plays of the period and the filters that the dots leave out for having no difficulty.</summary>
        public int WithoutDifficulty { get; init; }

        /// <summary>Whether every one of those is left out for the speed it was played at.</summary>
        public bool OnlyOtherSpeeds { get; init; }

        /// <summary>The plays of the list, in its order.</summary>
        public IReadOnlyList<ProfilePlay> Listed { get; init; } = Array.Empty<ProfilePlay>();

        /// <summary>The grades, speeds and mods the plays of the mode have, to choose a filter from.</summary>
        public IReadOnlyList<string> Grades { get; init; } = Array.Empty<string>();

        public IReadOnlyList<int> Rates { get; init; } = Array.Empty<int>();
        public IReadOnlyList<TextBuilt<string>> ModSets { get; init; } = Array.Empty<TextBuilt<string>>();

        /// <summary>How the rating moved in the last 30 days, or null without a rating then or now.</summary>
        public double? RatingChange { get; init; }

        /// <summary>The plays by difficulty, thinned where they would cover one another, easiest first.</summary>
        public IReadOnlyList<ProfileDot> Dots { get; init; } = Array.Empty<ProfileDot>();

        /// <summary>Works out what the graphs show. <paramref name="plays"/> are in the order they were played.</summary>
        public static ProfileInsights Build(IReadOnlyList<ProfilePlay> plays, ProfileFilter filter, ProfileMeasure measure, DateOnly today,
            TimeZoneInfo zone, ProfileListing? listing = null)
        {
            ArgumentNullException.ThrowIfNull(plays);
            ArgumentNullException.ThrowIfNull(zone);
            if (plays.Count == 0) return new ProfileInsights { Measure = measure, Today = today, Zone = zone };

            var days = new DateOnly[plays.Count];
            for (int i = 0; i < plays.Count; i++) days[i] = DayOf(plays[i].PlayedUtc, zone);
            bool allTime = filter.Period == ProfilePeriod.All;
            // A play without a readable date still counts and is listed; it has no place on a line of days.
            int dated = 0;
            while (dated < plays.Count && plays[dated].PlayedUtc == DateTime.MinValue) dated++;
            var from = !allTime ? today.AddDays(1 - (int)filter.Period) : dated < plays.Count ? days[dated] : today;

            var every = RatingByDay(plays, days);
            var shown = new List<ProfilePlay>(plays.Count);
            var shownDays = new List<DateOnly>(plays.Count);
            for (int i = 0; i < plays.Count; i++)
            {
                if (!filter.Matches(plays[i])) continue;
                shown.Add(plays[i]);
                shownDays.Add(days[i]);
            }
            var keptDays = shownDays.ToArray();
            var daily = filter.Narrows ? RatingByDay(shown, keptDays) : every;
            var counting = CountingPlays(plays);
            var inPeriod = new List<ProfilePlay>();
            for (int i = 0; i < plays.Count; i++)
            {
                if ((allTime || days[i] >= from) && filter.Matches(plays[i])) inPeriod.Add(plays[i]);
            }

            double? now = ValueAt(every, today), then = ValueAt(every, today.AddDays(-DeltaDays));
            var counts = new Dictionary<DateOnly, int>();
            foreach (var day in keptDays) counts[day] = counts.GetValueOrDefault(day) + 1;
            int weeks = (Math.Max(0, today.DayNumber - from.DayNumber) / 7) + 1;
            int group = (weeks + MaxBars - 1) / MaxBars;
            double seconds = plays.Sum(p => p.Seconds ?? 0.0);
            return new ProfileInsights
            {
                Measure = measure,
                Over = measure == ProfileMeasure.Rating ? Series(daily, from, today) : ByWeek(shown, keptDays, from, today, group, measure, wholeWeeks: !allTime),
                Weeks = group,
                Days = counts,
                Today = today,
                Zone = zone,
                FullCombos = plays.Count(p => p.R7Misses == 0),
                SecondsPlayed = plays.Any(p => p.Seconds != null) ? seconds : null,
                RatingChange = now is double latest && then is double earlier ? latest - earlier : null,
                Dots = DotsOf(inPeriod, counting),
                Top = BestPerChart(inPeriod.Where(p => p.Judged).ToList()).Take(RatedCharts).ToList(),
                WithoutDifficulty = inPeriod.Count(p => p.Judged && p.Difficulty == null),
                OnlyOtherSpeeds = inPeriod.All(p => !p.Judged || p.Difficulty != null || p.OtherSpeed),
                Listed = List(inPeriod, listing ?? ProfileListing.Default),
                Grades = plays.Where(p => p.Judged).Select(p => p.Grade).Distinct().OrderBy(GradeRank).ThenBy(g => g, StringComparer.Ordinal).ToList(),
                Rates = plays.Select(p => ProfileFilter.PermilleOf(p.Rate)).Distinct().Order().ToList(),
                ModSets = plays.Select(p => p.Mods).DistinctBy(mods => mods.Value).OrderBy(mods => mods.Value, StringComparer.Ordinal).ToList()
            };
        }

        public static DateOnly DayOf(DateTime utc, TimeZoneInfo zone) =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

        // The order the best plays are ranked in; the same as the top plays query's.
        private static int Compare(ProfilePlay a, ProfilePlay b)
        {
            int by = (a.Rating ?? -1.0).CompareTo(b.Rating ?? -1.0);
            if (by == 0) by = a.R7AccuracyE5.CompareTo(b.R7AccuracyE5);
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

        // Weeks of seven days counted back from today, oldest first. A week without plays is a gap of the averages and an
        // empty bar of the number of plays. Over a set period only whole weeks are shown: a bar of fewer days would read as a
        // quiet week.
        private static List<ProfilePoint> ByWeek(IReadOnlyList<ProfilePlay> plays, DateOnly[] days, DateOnly from, DateOnly today,
            int group, ProfileMeasure measure, bool wholeWeeks)
        {
            int length = 7 * group;
            int span = Math.Max(0, today.DayNumber - from.DayNumber) + 1;
            int buckets = wholeWeeks ? span / length : (span + length - 1) / length;
            var sums = new double[buckets];
            var counts = new int[buckets];
            for (int i = 0; i < plays.Count; i++)
            {
                if (days[i] < from || days[i] > today || (today.DayNumber - days[i].DayNumber) / length >= buckets) continue;
                double? value = measure switch
                {
                    ProfileMeasure.Accuracy => plays[i].R7Accuracy,
                    ProfileMeasure.Timing => plays[i].TimingMs,
                    _ => 1.0
                };
                if (value is not double v || !double.IsFinite(v)) continue;
                int bucket = (today.DayNumber - days[i].DayNumber) / length;
                sums[bucket] += v;
                counts[bucket]++;
            }

            var result = new List<ProfilePoint>(buckets);
            for (int bucket = buckets - 1; bucket >= 0; bucket--)
            {
                var start = today.AddDays(-(bucket * length + length - 1));
                if (measure == ProfileMeasure.Plays) result.Add(new ProfilePoint(start, counts[bucket]));
                else if (counts[bucket] > 0) result.Add(new ProfilePoint(start, sums[bucket] / counts[bucket]));
            }
            return result;
        }

        private static int GradeRank(string grade) => grade switch
        {
            "SS" => 0, "S" => 1, "A" => 2, "B" => 3, "C" => 4, "D" => 5, "F" => 6, _ => 7
        };

        // Every word of the search has to be in the title or the level. Plays that tie are ordered newest first.
        private static IReadOnlyList<ProfilePlay> List(IReadOnlyList<ProfilePlay> plays, ProfileListing listing)
        {
            var list = listing.BestOnly ? BestPerChart(plays) : plays.ToList();
            var words = listing.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0)
                list = list.Where(p => words.All(w => p.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
                    || p.Level.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();

            Comparison<ProfilePlay> by = listing.Sort switch
            {
                ProfileSort.Grade => (a, b) => GradeRank(b.Grade).CompareTo(GradeRank(a.Grade)),
                ProfileSort.Title => (a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase),
                ProfileSort.Difficulty => (a, b) => (a.Difficulty ?? -1.0).CompareTo(b.Difficulty ?? -1.0),
                ProfileSort.Speed => (a, b) => a.Rate.CompareTo(b.Rate),
                ProfileSort.Accuracy => (a, b) => (a.Accuracy ?? -1.0).CompareTo(b.Accuracy ?? -1.0),
                ProfileSort.Misses => (a, b) => (a.Misses ?? 0).CompareTo(b.Misses ?? 0),
                // By how far off, early or late alike; a play without a measure counts as furthest.
                ProfileSort.Timing => (a, b) => Math.Abs(a.TimingMs ?? double.MaxValue).CompareTo(Math.Abs(b.TimingMs ?? double.MaxValue)),
                ProfileSort.Rating => (a, b) => (a.Rating ?? -1.0).CompareTo(b.Rating ?? -1.0),
                _ => (a, b) => a.PlayedUtc.CompareTo(b.PlayedUtc)
            };
            int direction = listing.Ascending ? 1 : -1;
            // A play not judged has no result to be ordered by, so it follows the judged ones in either direction.
            bool byResult = listing.Sort is ProfileSort.Grade or ProfileSort.Accuracy or ProfileSort.Misses or ProfileSort.Timing or ProfileSort.Rating;
            list.Sort((a, b) =>
            {
                if (byResult && a.Judged != b.Judged) return a.Judged ? -1 : 1;
                int order = by(a, b) * direction;
                if (order == 0) order = b.PlayedUtc.CompareTo(a.PlayedUtc);
                return order != 0 ? order : b.Id.CompareTo(a.Id);
            });
            return list;
        }

        private static List<ProfileDot> DotsOf(List<ProfilePlay> plays, HashSet<long> counting)
        {
            var rated = plays.Where(p => p.Judged && p.Difficulty is double d && double.IsFinite(d)).ToList();
            if (rated.Count == 0) return new List<ProfileDot>();
            double left = rated.Min(p => p.Difficulty!.Value), right = rated.Max(p => p.Difficulty!.Value);
            double low = rated.Min(p => p.R7Accuracy!.Value);
            var cells = new Dictionary<(int, int), ProfileDot>();
            foreach (var play in rated)
            {
                double difficulty = play.Difficulty!.Value;
                var cell = ((int)((difficulty - left) / Math.Max(1e-9, right - left) * DotColumns),
                    (int)((play.R7Accuracy!.Value - low) / Math.Max(1e-9, 100.0 - low) * DotRows));
                bool counts = counting.Contains(play.Id);
                if (!cells.TryGetValue(cell, out var shown) || counts && !shown.Counts)
                    cells[cell] = new ProfileDot(play, difficulty, play.R7Accuracy!.Value, counts);
            }
            return cells.Values.OrderBy(d => d.Difficulty).ThenBy(d => d.Accuracy).ThenBy(d => d.Play.Id).ToList();
        }
    }
}
