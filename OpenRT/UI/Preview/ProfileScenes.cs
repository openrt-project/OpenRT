using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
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

        /// <summary>A mode with a full list of top plays.</summary>
        public static ProfileScene Overview(KeymodeKey? keymode = null, MenuRailStyle rail = MenuRailStyle.IconsAndLabels)
        {
            var mode = keymode ?? KeymodeKey.Vsrg(4);
            var plays = Charts.Select((chart, i) => new ProfileTopPlayRow(
                i + 1, $"sample-{i}", $"{chart.Title} [{chart.Level}]", i < 3 ? "S" : i < 9 ? "A" : "B",
                99.1 - i * 0.62, 18.6 - i * 0.37, i % 4 == 1 ? 1.1 : 1.0, i % 5 == 2 ? "MR" : "",
                "2026-12-20T08:00:00Z", $"{i + 1}d ago", 984_200 - i * 4100, 612 - i * 9, $"Replays/sample-{i}.ortr")).ToList();
            string[] labels = mode.Mode != GameMode.Vsrg ? Array.Empty<string>()
                : (mode.HasScratch ? ProfileSkillsetLabels.VsrgScratch : ProfileSkillsetLabels.VsrgNonScratch).ToArray();
            var bars = labels.Select((label, i) => new ProfileSkillsetBar(label, 17.9 - i * 0.82, (17.9 - i * 0.82) / 18.0)).ToList();
            var summary = new ProfileModeSummary(mode, 412, 16.86, 96.25, 99.10, bars, plays)
            {
                PlayingSinceUtc = new DateTime(2026, 1, 12, 0, 0, 0, DateTimeKind.Utc)
            };
            return Scene(mode, rail) with { LoadState = ProfileLoadState.Success, Summary = summary };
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
            yield return ("overview-scratch", Overview(KeymodeKey.Vsrg(8, 1UL)));
            yield return ("overview-typing", Overview(KeymodeKey.Typing));
            yield return ("icons-only", Overview(rail: MenuRailStyle.IconsOnly));
            yield return ("empty", Empty());
            yield return ("loading", Loading());
            yield return ("broken", Broken());
        }
    }
}
