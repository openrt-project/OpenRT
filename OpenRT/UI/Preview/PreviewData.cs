using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// One difficulty as the preview screens show it. <paramref name="ArtPending"/> is true while <paramref name="BackgroundPath"/>
    /// is null only because the set's art has not been unpacked yet, so it may still appear; false when the song has none.
    /// <paramref name="Rating"/> is the rating the screens show for the difficulty at the selected speed.
    /// </summary>
    public record PreviewChart(
        string Title, string Artist, string Mapper, string Difficulty, ShownRating Rating, double Bpm,
        int LengthSeconds, int Notes, double Od, string Language, int DifficultiesInSet,
        string? BackgroundPath, Colour4 ArtColour, Colour4 VibrantColour, bool ArtPending = false,
        KeymodeKey Keymode = default, SkillsetRatings? Skillsets = null)
    {
        // What a chart carries for a name its file does not give.
        private static readonly BeatmapMeta Unnamed = new();

        private readonly string title = Title, artist = Artist, mapper = Mapper;

        public string Title { get => TitleWords(title); init => title = value; }

        public string Artist { get => ArtistWords(artist); init => artist = value; }

        public string Mapper { get => MapperWords(mapper); init => mapper = value; }

        /// <summary>What the stand-in picture of a song without art is made from: the stored names, whatever the words.</summary>
        public uint ArtSeed => ArtPlaceholder.SeedOf(title, artist);

        /// <summary>The words that show for a stored title, which may be the stand-in of a chart that gives none.</summary>
        internal static string TitleWords(string stored) => stored == Unnamed.SongName ? Texts.Common.SongTitleMissing() : stored;

        /// <summary><see cref="TitleWords"/> for the maker of the music.</summary>
        internal static string ArtistWords(string stored) => stored == Unnamed.ArtistName ? Texts.Common.ArtistNameMissing() : stored;

        /// <summary><see cref="TitleWords"/> for the maker of the chart.</summary>
        internal static string MapperWords(string stored) => stored == Unnamed.Mapper ? Texts.Common.MapperNameMissing() : stored;
    }

    /// <summary>
    /// The charts the previews draw: the player's own library when it has any (real titles, stars and
    /// background art), otherwise the invented samples.
    /// </summary>
    public sealed class PreviewData
    {
        public IReadOnlyList<PreviewChart> Charts { get; }
        public bool IsLibrary { get; }

        private PreviewData(IReadOnlyList<PreviewChart> charts, bool isLibrary)
        {
            Charts = charts;
            IsLibrary = isLibrary;
        }

        /// <summary>At most this many sets feed a preview: enough to scroll, and each one's art is analysed.</summary>
        public const int MaxSets = 12;

        public static PreviewData Load(UiImageCache? images, string dataRoot)
        {
            using var database = OpenRtDatabase.Open(dataRoot, writable: false);
            var store = new LibraryStore(database);
            var sets = ChartLibrary.LoadAll(dataRoot, store).Take(MaxSets).ToList();
            foreach (var set in sets) RtmParser.ExtractMedia(set, ChartLibrary.MediaDirectory(dataRoot));
            return sets.Count > 0 ? FromSets(sets, images) : Samples();
        }

        /// <param name="ratingOf">The rating each difficulty shows; the star rating stored with the chart when null.</param>
        /// <param name="skillsetsOf">Optional per-skillset breakdown for rated VSRG charts.</param>
        public static PreviewData FromSets(
            IEnumerable<BeatmapSet> sets,
            UiImageCache? images,
            Func<BeatmapDifficulty, ShownRating>? ratingOf = null,
            Func<BeatmapDifficulty, SkillsetRatings?>? skillsetsOf = null)
        {
            var charts = new List<PreviewChart>();
            foreach (var set in sets)
            {
                foreach (var diff in set.Difficulties)
                {
                    string? background = diff.BackgroundFilePath ?? set.BackgroundFilePath;
                    var rating = ratingOf?.Invoke(diff) ?? ShownRating.Rated(RatingKind.Official, diff.StarRating);
                    var fallback = UiSkin.RatingColour(rating);
                    charts.Add(new PreviewChart(
                        set.TitleOf(diff), set.ArtistOf(diff), set.Meta.Mapper, diff.Name, rating, set.BpmOf(diff),
                        ChartTime.ToWholeSeconds(diff.Length), diff.NoteCount, diff.OverallDifficulty, set.Meta.Language,
                        set.Difficulties.Count, background,
                        images?.AverageColour(background) ?? fallback,
                        images?.VibrantColour(background) ?? fallback,
                        Keymode: diff.Keymode,
                        Skillsets: skillsetsOf?.Invoke(diff)));
                }
            }
            return new PreviewData(charts, true);
        }

        public static PreviewData Samples()
        {
            var charts = PreviewSamples.Charts.Select(c => new PreviewChart(
                c.Title, c.Artist, c.Mapper, c.Difficulty, ShownRating.Rated(RatingKind.Rhythm, c.Rating), c.Bpm, c.LengthSeconds, c.Notes, c.Od, "instrumental",
                PreviewSamples.Charts.Count(x => x.Title == c.Title), null, Colour4.FromHex(c.ArtColour), Colour4.FromHex(c.ArtColour))).ToList();
            return new PreviewData(charts, false);
        }
    }
}
