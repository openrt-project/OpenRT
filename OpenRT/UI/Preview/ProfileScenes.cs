using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay.Mods;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>The profile page in each of its states, over invented plays, for captures and audits.</summary>
    public static class ProfileScenes
    {
        private static readonly (string Title, string Level)[] Charts =
        {
            ("Midnight Pulse", "Another"), ("Turntable Horizon", "Another"), ("Skyline Cascade", "Hyper"), ("Amber Drift", "Insane"),
            ("Lantern Parade", "Hyper"), ("Glass Harbor", "Another"), ("Paper Comet", "Insane"), ("Violet Engine", "Another"),
            ("Midnight Tram", "Hyper"), ("Sugar Static", "Hyper"), ("Slow Fireworks", "Another"), ("Copper Rain", "Insane"),
            ("Orbit Garden", "Another"), ("Tin Lighthouse", "Hyper"),
            ("The Extraordinarily Long Voyage of the Paper Lantern Across the Midnight Harbor (Extended Sunrise Version)", "Another"),
            ("紙灯籠のゆくえ", "Insane"), ("종이 등불의 항해", "Hyper"), ("Second Aurora", "Another"), ("Kite Season", "Hyper"),
            ("Last Bus Home", "Insane")
        };

        private static readonly IReadOnlyList<ProfileModeTab> Tabs = SongSelectKeymodeTabs.CoreKeymodes
            .Append(KeymodeKey.Vsrg(9))
            .Select(k => new ProfileModeTab(k, 20))
            .ToList();

        private static readonly NowPlaying Player = new("Midnight Pulse", "Sora Takahashi", 51_000, 134_000, MusicPlayerState.Playing, true, true)
        {
            Liked = true,
            CanOpen = true
        };

        /// <summary>The day the invented plays are looked at from.</summary>
        public static readonly DateOnly Today = new(2026, 12, 21);

        /// <summary>A year of invented plays of one mode, improving slowly, in the order played.</summary>
        public static IReadOnlyList<ProfilePlay> History()
        {
            var plays = new List<ProfilePlay>();
            var random = new Random(7);
            var start = new DateTime(2026, 1, 12, 18, 0, 0, DateTimeKind.Utc);
            int days = Today.DayNumber - DateOnly.FromDateTime(start).DayNumber;
            for (int day = 0; day <= days; day++)
            {
                if (random.NextDouble() > 0.4 && day < days - 2) continue;
                int count = 1 + (int)(random.NextDouble() * random.NextDouble() * 6);
                for (int i = 0; i < count; i++)
                {
                    double form = 11.5 + 5.0 * day / days;
                    double difficulty = Math.Max(6.0, form + (random.NextDouble() - 0.62) * 6.0);
                    double accuracy = Math.Min(99.92, 98.4 - Math.Max(0.0, difficulty - form + 2.4) * 2.1 - random.NextDouble() * 5.0);
                    int chart = random.Next(Charts.Length);
                    plays.Add(new ProfilePlay
                    {
                        Id = plays.Count + 1,
                        ChartHash = $"sample-{chart}-{(int)difficulty}",
                        Title = Charts[chart].Title,
                        Level = Charts[chart].Level,
                        ChartName = Charts[chart].Level,
                        // Charts are not rated at every speed, so some plays have no difficulty.
                        Difficulty = i % 5 == 4 ? null : difficulty,
                        OtherSpeed = i % 5 == 4,
                        Grade = accuracy >= 95 ? "S" : accuracy >= 90 ? "A" : "B",
                        Accuracy = accuracy,
                        R7Accuracy = accuracy,
                        R7AccuracyE5 = (long)(accuracy * 100_000),
                        R7Misses = accuracy >= 95 ? 0 : (int)(95 - accuracy) + 1,
                        Rules = StandInWords.Say("R7"),
                        Rating = difficulty * Math.Max(0.4, 1.0 - (98.5 - accuracy) * 0.035),
                        Rate = i % 5 == 4 ? 1.1 : 1.0,
                        Misses = accuracy >= 95 ? 0 : (int)(95 - accuracy) + 1,
                        TimingMs = -5.0 * (days - day) / days + random.NextDouble() * 4.0 - 2.0,
                        Seconds = 118 + chart * 3,
                        PlayedUtc = start.AddDays(day).AddMinutes(i * 4),
                        ReplayPath = $"Replays/sample-{plays.Count}.ortr",
                        CanWatch = true
                    });
                }
            }
            // The newest two plays: one made at a stricter level, shown as it was played and rated at R7, and one that has
            // not been judged yet.
            var last = start.AddDays(days);
            plays.Add(new ProfilePlay
            {
                Id = plays.Count + 1,
                ChartHash = "sample-strict",
                Title = "Glass Harbor",
                Level = "Insane",
                Difficulty = 16.2,
                Grade = "B",
                Accuracy = 89.42,
                Misses = 7,
                R7Accuracy = 94.10,
                R7AccuracyE5 = 9_410_000,
                R7Misses = 3,
                Rules = StandInWords.Say("R9"),
                Rating = 13.62,
                TimingMs = -0.6,
                Seconds = 134,
                PlayedUtc = last.AddHours(1),
                ReplayPath = "Replays/sample-strict.ortr",
                CanWatch = true
            });
            plays.Add(new ProfilePlay
            {
                Id = plays.Count + 1,
                ChartHash = "sample-waiting",
                Title = "Paper Comet",
                Level = "Another",
                Difficulty = 15.4,
                Grade = "-",
                Rules = StandInWords.Say("R7"),
                Seconds = 121,
                PlayedUtc = last.AddHours(2),
                ReplayPath = "Replays/sample-waiting.ortr",
                CanWatch = true
            });
            return plays;
        }

        private static ProfileInsights Insights(ProfilePeriod period, ProfileMeasure measure = ProfileMeasure.Rating, ProfileListing? listing = null,
            string? grade = null) =>
            ProfileInsights.Build(History(), new ProfileFilter(period, grade), measure, Today, TimeZoneInfo.Utc, listing);

        /// <summary>A mode with a year of plays.</summary>
        public static ProfileScene Overview(KeymodeKey? keymode = null, MenuRailStyle rail = MenuRailStyle.IconsAndLabels)
        {
            var mode = keymode ?? KeymodeKey.Vsrg(4);
            var history = History();
            // The card's numbers are worked out from the same plays as the graphs, so that they say the same.
            double overall = Insights(ProfilePeriod.All).Over[^1].Value;
            var top = ProfileInsights.BestPerChart(history).Take(ProfileInsights.RatedCharts).Select((play, i) => new ProfileTopPlayRow(
                i + 1, play.ChartHash, $"{play.Title} [{play.Level}]", play.Grade, play.R7Accuracy ?? double.NaN, play.Rating ?? 0.0, PlaybackSpeed.FromRate(play.Rate), play.Mods.Value,
                play.PlayedUtc.ToString("O"), 0, 0, play.ReplayPath)).ToList();
            string[] labels = mode.Mode != GameMode.Vsrg ? Array.Empty<string>()
                : (mode.HasScratch ? ProfileSkillsetLabels.VsrgScratch : ProfileSkillsetLabels.VsrgNonScratch).ToArray();
            var bars = labels.Select((label, i) => new ProfileSkillsetBar(label, overall * (1.06 - i * 0.034), 0.97 - i * 0.031)).ToList();
            var summary = new ProfileModeSummary(mode, history.Count, overall, history.Average(p => p.R7Accuracy), history.Max(p => p.R7Accuracy), bars, top)
            {
                PlayingSinceUtc = history[0].PlayedUtc
            };
            return Scene(mode, rail) with { LoadState = ProfileLoadState.Success, Summary = summary, Insights = Insights(ProfilePeriod.Quarter) };
        }

        private static ProfileScene Scene(KeymodeKey mode, MenuRailStyle rail) => new()
        {
            Player = new ProfilePlayerIdentity("Mira"),
            Tabs = Tabs,
            ActiveTab = Math.Max(0, Tabs.ToList().FindIndex(t => t.Keymode == mode)),
            NowPlaying = Player,
            RailStyle = rail
        };

        public static ProfileScene Loading() => Scene(KeymodeKey.Vsrg(4), MenuRailStyle.IconsAndLabels) with { LoadState = ProfileLoadState.Loading };

        public static ProfileScene Broken() => Scene(KeymodeKey.Vsrg(4), MenuRailStyle.IconsAndLabels) with { LoadState = ProfileLoadState.Error };

        public static ProfileScene Empty()
        {
            var mode = KeymodeKey.Vsrg(9);
            var summary = new ProfileModeSummary(mode, 0, null, null, null,
                ProfileSkillsetLabels.VsrgNonScratch.Select(l => new ProfileSkillsetBar(l, 0, 0)).ToList(),
                Array.Empty<ProfileTopPlayRow>());
            return Scene(mode, MenuRailStyle.IconsAndLabels) with { LoadState = ProfileLoadState.Success, Summary = summary };
        }

        public static IEnumerable<(string Name, ProfileScene Scene)> All()
        {
            yield return ("overview", Overview());
            yield return ("overview-reading", Overview() with { MainTip = 50, DotTip = 12, DayTip = Today.AddDays(-9) });
            foreach (var measure in new[] { ProfileMeasure.Accuracy, ProfileMeasure.Timing, ProfileMeasure.Plays })
                yield return ($"overview-{measure.ToString().ToLowerInvariant()}",
                    Overview() with { Measure = measure, Insights = Insights(ProfilePeriod.Quarter, measure), MainTip = 4 });
            yield return ("plays", Overview() with { View = ProfileTab.Plays, SelectedRow = 1, ActionFocus = ProfileHitKind.RowWatch });
            var newest = new ProfileListing(ProfileSort.Date, false, true, "");
            yield return ("plays-newest", Overview() with { View = ProfileTab.Plays, Listing = newest, Insights = Insights(ProfilePeriod.Quarter, listing: newest) });
            var nothing = ProfileListing.Default with { Query = StandInWords.Say("zzz") };
            yield return ("plays-nothing", Overview() with
            {
                View = ProfileTab.Plays,
                Listing = nothing,
                Filter = new ProfileFilter(ProfilePeriod.Quarter, Grade: "S", RatePermille: 1100, Mods: ""),
                Insights = Insights(ProfilePeriod.Quarter, listing: nothing)
            });
            yield return ("overview-scratch", Overview(KeymodeKey.Vsrg(8, 1UL)));
            yield return ("overview-filtered", Overview() with
            {
                Filter = new ProfileFilter(ProfilePeriod.Quarter, Grade: "A"),
                Insights = Insights(ProfilePeriod.Quarter, grade: "A")
            });
            yield return ("overview-typing", Overview(KeymodeKey.Typing));
            yield return ("signed-in", Overview() with { Player = ProfilePlayerIdentity.Build(new AccountState.SignedIn("Nova"), "Practice") });
            yield return ("icons-only", Overview(rail: MenuRailStyle.IconsOnly));
            yield return ("empty", Empty());
            yield return ("loading", Loading());
            yield return ("broken", Broken());
        }
    }
}
