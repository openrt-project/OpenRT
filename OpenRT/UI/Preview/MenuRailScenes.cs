using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Preview
{
    /// <summary>Song select as the game draws it, with the menu rail and the header player, for captures and audits.</summary>
    public static class MenuRailScenes
    {
        public const string LongTitle = "The Extraordinarily Long Voyage of the Paper Lantern Across the Midnight Harbor (Extended Sunrise Version)";

        /// <summary>A library with the four core modes.</summary>
        public static IReadOnlyList<SongSelectKeymodeTab> FourModes { get; } = new[]
        {
            Mode(KeymodeKey.Typing, 214), Mode(KeymodeKey.Vsrg(4), 1204), Mode(KeymodeKey.Vsrg(7), 186), Mode(KeymodeKey.Vsrg(8, 1UL), 42)
        };

        /// <summary>A library with twelve mode tabs, as BMS charts bring in; 8 lanes is a core tab without songs here.</summary>
        public static IReadOnlyList<SongSelectKeymodeTab> TwelveModes { get; } = new[]
        {
            Mode(KeymodeKey.Typing, 214), Mode(KeymodeKey.Vsrg(4), 1204), Mode(KeymodeKey.Vsrg(5), 38), Mode(KeymodeKey.Vsrg(6), 55),
            Mode(KeymodeKey.Vsrg(7), 186), Mode(KeymodeKey.Vsrg(8, 1UL), 0), Mode(KeymodeKey.Vsrg(9), 73), Mode(KeymodeKey.Vsrg(10), 12),
            Mode(KeymodeKey.Vsrg(12), 9), Mode(KeymodeKey.Vsrg(14), 4), Mode(KeymodeKey.Vsrg(16, 0x8001UL), 1371), Mode(KeymodeKey.Vsrg(18), 1)
        };

        private static SongSelectKeymodeTab Mode(KeymodeKey keymode, int songs) => new(keymode, songs * 2, songs)
        {
            Layouts = keymode.Mode == GameMode.Vsrg ? KeymodeKey.LayoutsWith(keymode.KeyCount) : null
        };

        /// <summary>
        /// The sample song select of <paramref name="charts"/> with <paramref name="modes"/> as its mode tabs, the one at
        /// <paramref name="activeMode"/> in use, a song playing and no popover.
        /// </summary>
        public static SongSelectView Build(
            IReadOnlyList<PreviewChart> charts, IReadOnlyList<SongSelectKeymodeTab> modes, int activeMode = 1,
            MenuRailStyle style = MenuRailStyle.IconsAndLabels, string? title = null)
        {
            var view = UiCapture.BuildVsrgSongSelectView(charts);
            var song = view.Selected! with { Title = title ?? view.Selected!.Title };
            var rows = view.Rows.Select((row, i) => i == 0 ? song : row).ToList();
            var sets = view.SetCharts.Select((chart, i) => i == 0 ? song : chart).ToList();
            return view with
            {
                Theme = song,
                Selected = song,
                Rows = rows,
                SetCharts = sets,
                Tabs = modes.Select(m => m.Label).ToList(),
                ModeTabs = modes,
                ActiveTabIndex = activeMode,
                Mods = System.Array.Empty<string>(),
                // The widest built-in name, so the pill leaves the tabs the least room a lane mode gives them.
                ScoringPopover = view.ScoringPopover! with { IsOpen = false, ActivePillLabel = StandInWords.Say("osu!mania · OD 10.0") },
                Player = new NowPlaying(song.Title, song.Artist, 51_000, 134_000, MusicPlayerState.Playing, CanPrevious: true, CanNext: true)
                {
                    Liked = true,
                    CanOpen = true
                },
                RailStyle = style
            };
        }

        /// <summary>The same screen before any song is in the library.</summary>
        public static SongSelectView NoSong(IReadOnlyList<PreviewChart> charts) => Build(charts, FourModes) with
        {
            State = LibraryState.Empty,
            Selected = null,
            SetCharts = System.Array.Empty<PreviewChart>(),
            Rows = System.Array.Empty<PreviewChart>(),
            SelectedRow = -1,
            TotalRows = 0,
            Scores = System.Array.Empty<ScoreRow>(),
            ScoreState = ScoreListState.Empty,
            CountText = StandInWords.Say("0 difficulties"),
            Player = new NowPlaying("", "", 0, 0, MusicPlayerState.NothingToPlay, CanPrevious: false, CanNext: false)
        };
    }
}
