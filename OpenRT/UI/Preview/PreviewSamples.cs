using System.Collections.Generic;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Preview
{
    /// <summary>Invented charts and results shared by every preview, so variants differ only in style.</summary>
    public static class PreviewSamples
    {
        /// <param name="ArtColour">Stand-in for the dominant colour of the song's background art.</param>
        /// <param name="Rating">The Rhythm Rating the sample shows.</param>
        public record SampleChart(string Title, string Artist, string Mapper, string Difficulty, double Bpm, int LengthSeconds, int Notes, double Od, double Rating, string ArtColour);

        public static readonly SampleChart[] Charts =
        {
            new("Paper Satellites", "The Lantern Club", "keysmith", "Orbit", 174, 148, 1342, 8.0, 31.4, "#E8743B"),
            new("Paper Satellites", "The Lantern Club", "keysmith", "Launch", 174, 148, 802, 7.0, 19.8, "#E8743B"),
            new("Glass Harbour", "Mira Vale", "tidewright", "Undertow", 160, 201, 1510, 8.5, 27.9, "#2BB3A3"),
            new("Velvet Static", "Northbound Echo", "lowercase", "Feedback", 200, 132, 1689, 9.0, 36.2, "#C74B8B"),
            new("Small Hours", "Aster & Finch", "quietkeys", "Insomnia", 92, 176, 512, 6.0, 12.6, "#5B6EE1"),
            new("Copper Weather", "Juno Park", "drizzle", "Monsoon", 140, 189, 1104, 7.5, 24.1, "#C98A3E"),
            new("Midnight Typesetter", "Hollow Gramophone", "serif", "Kerning", 186, 163, 1455, 8.5, 33.0, "#8E7CC3"),
            new("Lighthouse Protocol", "Static Gardens", "beacon", "Signal", 128, 214, 930, 7.0, 21.7, "#E2C044"),
        };

        public static readonly ScoreRow[] LocalScores =
        {
            new("S", 8_412_660, 97.84, 1187, "DT", "just now", JudgeLabel: "J7", PlayerName: "Nova", IsOwnPlay: true),
            new("A", 7_905_310, 95.12, 842, "", "yesterday", JudgeLabel: "J4", PlayerName: "Mira", IsOwnPlay: false),
            new("A", 7_610_045, 94.37, 655, "", "3 days ago", JudgeLabel: "Official", PlayerName: "Nova", IsOwnPlay: true),
            new("B", 6_998_120, 91.80, 403, "HT", "last week", JudgeLabel: "J6", PlayerName: "Sora", IsOwnPlay: false),
            new("B", 6_540_900, 90.02, 377, "", "2 weeks ago", JudgeLabel: "J4", PlayerName: "Nova", IsOwnPlay: true),
        };

        /// <summary>
        /// The song select preview of <paramref name="data"/> in <paramref name="state"/> with chart <paramref name="selected"/>
        /// chosen: every chart listed from the top, invented mods, scores and status lines, and every planned tab.
        /// </summary>
        public static SongSelectView SongSelect(PreviewData data, LibraryState state, int selected)
        {
            var charts = data.Charts;
            int index = System.Math.Clamp(selected, 0, charts.Count - 1);
            var chart = charts[index];
            bool hasLibrary = state is LibraryState.Loaded or LibraryState.Error;
            var setCharts = charts.Where(x => x.Title == chart.Title && x.Artist == chart.Artist).ToList();
            var say = StandInWords.Say;
            (string, string, float)? status = state switch
            {
                LibraryState.Loading => (say("Importing charts"), say("3 of 12"), 0.25f),
                LibraryState.Error => (say("2 charts could not be read"), say("Copper Weather.rtm: meta.json is missing"), 0f),
                _ => null
            };
            var scoreState = state switch
            {
                LibraryState.Loading => ScoreListState.Loading,
                LibraryState.Empty => ScoreListState.Empty,
                _ => ScoreListState.Ready
            };
            return new SongSelectView(
                state, chart, hasLibrary ? chart : null, setCharts, charts, FirstRow: 0, RowOffset: 0f, SelectedRow: index, TotalRows: charts.Count,
                new[] { say("Play"), say("Browse"), say("Editor"), say("Replays") }, new[] { say("AT"), say("DT 1.5×") },
                SearchText: "", hasLibrary ? say($"Search {charts.Count} charts, artists and mappers") : say("Search"), SortLabel: say("Rating"),
                state == LibraryState.Empty
                    ? Array.Empty<ScoreRow>()
                    : LocalScores.Select(row => row with { Mods = say(row.Mods), When = say(row.When), JudgeLabel = say(row.JudgeLabel!) }).ToArray(),
                status, say("Drop .rtm files into the Beatmaps folder, or find charts in Browse."),
                new[] { say("Browse charts"), say("Open folder") }, ListMessage: null,
                new[] { ("Enter", say("Play")), ("F1", say("Mods")), ("Ctrl+O", say("Settings")), ("F2", say("Browse")) },
                hasLibrary ? say($"{charts.Count} difficulties") : "",
                Player: hasLibrary
                    ? new NowPlaying(chart.Title, chart.Artist, chart.LengthSeconds * 1000.0 / 4.0, chart.LengthSeconds * 1000.0, MusicPlayerState.Playing, CanPrevious: true, CanNext: true)
                    : new NowPlaying("", "", 0, 0, MusicPlayerState.NothingToPlay, CanPrevious: false, CanNext: false),
                ScoreState: scoreState);
        }

        /// <summary>An invented finished play for the results preview.</summary>
        public static PlayResult Result()
        {
            var say = StandInWords.Say;
            return new PlayResult(
                "S", 8_412_660, 97.84, 1187, null, 1203, 98, 21, 6, 14, say("Rating"), "31.42",
                HitErrors(), TimingRangeMs: 60, PerfectWindowMs: 16, GreatWindowMs: 40, say("DT 1.5×"), say("Played just now"),
                HasReplay: true, JudgeLabelWords: say("J4"), CanWatchReplay: true, PlayerNameWords: "Nova");
        }

        /// <summary>Hit errors in milliseconds (negative = early) for the results graph, deterministic.</summary>
        public static IReadOnlyList<double> HitErrors()
        {
            var errors = new List<double>();
            uint state = 2463534242;
            for (int i = 0; i < 320; i++)
            {
                // xorshift32: a fixed sequence, so every capture shows the same spread.
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                double u1 = (state % 10000) / 10000.0 + 1e-4;
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                double u2 = (state % 10000) / 10000.0;
                double gaussian = System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2);
                errors.Add(gaussian * 14.0 - 3.0);
            }
            return errors;
        }
    }
}
