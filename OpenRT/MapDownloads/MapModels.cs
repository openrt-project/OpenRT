using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace OpenRT.MapDownloads
{
    /// <summary>One map as the server lists it: its latest version that may be passed on.</summary>
    /// <param name="Game">The game the map was made for, such as <c>rhythmtyper</c> or <c>osu</c>; kept as the server writes it.</param>
    /// <param name="Modes">The layouts of the difficulties, such as <c>30k</c> or <c>7k1s</c>, kept as the server writes them.</param>
    /// <param name="Author">Who has to be credited for the chart work.</param>
    /// <param name="Credits">Who else has to be named wherever <paramref name="Author"/> is.</param>
    /// <param name="Cover">SHA-256 of the picture shown in lists; null for a map without one.</param>
    /// <param name="Music">SHA-256 of the music file, for a preview; null when the answer names none.</param>
    /// <param name="PreviewMilliseconds">Where the preview starts in the music; null when the map names no place.</param>
    public sealed record ListedMap(
        long Number,
        long Version,
        string Game,
        IReadOnlyList<string> Modes,
        string Title,
        string Artist,
        string Author,
        IReadOnlyList<MapCredit> Credits,
        string Source,
        string Language,
        bool Explicit,
        string? Cover,
        string? Music,
        double? PreviewMilliseconds,
        long LengthSeconds,
        DateOnly? Added,
        long TotalBytes,
        IReadOnlyList<ListedDifficulty> Difficulties);

    /// <param name="Hash">The identity of the chart, the same the game computes from its notes and timing.</param>
    /// <param name="Rating">OpenRT's own difficulty; null for a chart without one.</param>
    public sealed record ListedDifficulty(
        long Chart,
        string Hash,
        string Name,
        string Mode,
        long Notes,
        long LengthSeconds,
        double OverallDifficulty,
        double? Rating);

    /// <param name="Link">A page about them, <c>http</c> or <c>https</c>; null when there is none.</param>
    public sealed record MapCredit(string Name, string? Link);

    /// <param name="Next">The cursor of the next page; null after the last map.</param>
    /// <param name="CloseMatches">Maps spelled like the search, only on a first page that found nothing.</param>
    public sealed record MapPage(IReadOnlyList<ListedMap> Maps, string? Next, IReadOnlyList<ListedMap> CloseMatches);

    public sealed record ModeCount(string Mode, long Maps);

    public sealed record GameCount(string Game, long Maps);

    /// <summary>The modes and games that have maps, with how many each has.</summary>
    public sealed record MapCounts(IReadOnlyList<ModeCount> Modes, IReadOnlyList<GameCount> Games);

    /// <param name="Name">The name inside the map, with <c>/</c> between folders, as the server writes it.</param>
    /// <param name="Address">Where the file is for a short time; null for a file inside a pack.</param>
    /// <param name="Pack">The pack that holds the file; null for a file of its own.</param>
    public sealed record MapFile(string Name, long Bytes, string Sha256, Uri? Address, string? Pack);

    /// <summary>The files of one version of a map.</summary>
    /// <param name="Expires">When the addresses stop working, by the server's clock.</param>
    /// <param name="Lifetime">How long the addresses work from the moment of the answer; null when the answer names no time of its own.</param>
    /// <param name="HasPacks">Whether files are held in packs, which this version of the game does not read.</param>
    public sealed record MapFileList(
        long Map,
        long Version,
        string Game,
        DateTimeOffset Expires,
        TimeSpan? Lifetime,
        IReadOnlyList<MapFile> Files,
        bool HasPacks);

    public enum MapSort
    {
        Newest,
        Title,
        Rating
    }

    /// <summary>What a list is filtered, searched and sorted by. Equal queries give the same list.</summary>
    public sealed record MapQuery
    {
        /// <summary>The longest search the server takes; a longer one is cut.</summary>
        public const int MaxTextRunes = 200;

        /// <summary>The most different words the server takes; further ones are left out.</summary>
        public const int MaxWords = 16;

        public const int MaxLanguageRunes = 64;

        public string? Text { get; init; }
        public string? Game { get; init; }
        public string? Mode { get; init; }
        public double? MinRating { get; init; }
        public double? MaxRating { get; init; }
        public int? MinLengthSeconds { get; init; }
        public int? MaxLengthSeconds { get; init; }
        public string? Language { get; init; }
        public bool IncludeExplicit { get; init; } = true;
        public MapSort Sort { get; init; } = MapSort.Newest;

        /// <summary>The order; null leaves the server's own for <see cref="Sort"/>.</summary>
        public bool? Ascending { get; init; }

        /// <summary>The query part of the address for one page of at most <paramref name="limit"/> maps.</summary>
        public string ToQueryString(string? cursor, int limit)
        {
            var text = new StringBuilder("limit=").Append(limit.ToString(CultureInfo.InvariantCulture));
            void Add(string name, string? value)
            {
                if (!string.IsNullOrEmpty(value)) text.Append('&').Append(name).Append('=').Append(Uri.EscapeDataString(value));
            }

            // A word given twice counts once, so leaving the second out finds the same.
            var words = (Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxWords);
            Add("q", Cut(string.Join(' ', words), MaxTextRunes));
            Add("game", Game);
            Add("mode", Mode);
            Add("min_rating", MinRating?.ToString(CultureInfo.InvariantCulture));
            Add("max_rating", MaxRating?.ToString(CultureInfo.InvariantCulture));
            Add("min_length", MinLengthSeconds?.ToString(CultureInfo.InvariantCulture));
            Add("max_length", MaxLengthSeconds?.ToString(CultureInfo.InvariantCulture));
            Add("language", Cut(Language, MaxLanguageRunes));
            if (!IncludeExplicit) Add("explicit", "false");
            Add("sort", Sort switch
            {
                MapSort.Title => "title",
                MapSort.Rating => "rating",
                _ => "newest"
            });
            if (Ascending is bool ascending) Add("order", ascending ? "asc" : "desc");
            Add("cursor", cursor);
            return text.ToString();
        }

        private static string? Cut(string? value, int runes)
        {
            string? trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed)) return null;
            int length = 0, taken = 0;
            foreach (Rune rune in trimmed.EnumerateRunes())
            {
                if (taken == runes) return trimmed[..length];
                length += rune.Utf16SequenceLength;
                taken++;
            }
            return trimmed;
        }
    }
}
