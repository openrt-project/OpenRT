using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Tests
{
    /// <summary>Builds sets and difficulties the way the chart index hands them out: counts filled in, notes not loaded.</summary>
    internal static class SearchTestData
    {
        public static BeatmapSet Set(
            string title,
            string artist = "Artist",
            string mapper = "Mapper",
            string tags = "",
            double bpm = 120,
            string language = "",
            string? key = null,
            params BeatmapDifficulty[] difficulties)
        {
            var set = new BeatmapSet
            {
                SetKey = key ?? title,
                FolderPath = "charts/" + (key ?? title),
                Meta = new BeatmapMeta
                {
                    SongName = title,
                    ArtistName = artist,
                    Mapper = mapper,
                    Tags = tags,
                    Bpm = bpm,
                    Language = language
                }
            };
            return With(set, difficulties);
        }

        public static BeatmapSet With(BeatmapSet set, params BeatmapDifficulty[] difficulties)
        {
            foreach (var difficulty in difficulties)
            {
                difficulty.ParentSet = set;
                set.Difficulties.Add(difficulty);
            }
            return set;
        }

        public static BeatmapDifficulty Diff(
            string name,
            double stars = 3,
            double od = 5,
            int notes = 100,
            int holds = 0,
            int typing = 0,
            int lengthMs = 60000,
            string? id = null) => new()
        {
            DiffId = id ?? name,
            Name = name,
            StarRating = stars,
            OverallDifficulty = od,
            NoteCount = notes,
            TapCount = notes - holds,
            HoldCount = holds,
            TypingSectionCount = typing,
            Length = ChartTime.FromMilliseconds(lengthMs),
            IsLoaded = false
        };

        public static List<string> Titles(IEnumerable<OpenRT.Beatmaps.Filtering.FilteredSet> results)
        {
            var titles = new List<string>();
            foreach (var result in results)
                titles.Add(result.Set.Meta.SongName);
            return titles;
        }
    }
}
