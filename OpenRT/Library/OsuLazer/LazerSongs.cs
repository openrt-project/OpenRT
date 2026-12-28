using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// One file of a set. The name is only what the song calls the file, and never a path; the file lies where its hash says
    /// (<see cref="LazerLocation.FileOf"/>).
    /// </summary>
    /// <param name="Name">The name inside the song, with '/' between folders. When two files have one name, osu! takes the first.</param>
    /// <param name="Hash">The SHA-256 of the content, as 64 hexadecimal digits.</param>
    public sealed record LazerFile(string Name, string Hash);

    /// <summary>One osu!mania chart of a set.</summary>
    /// <param name="Hash">The <see cref="LazerFile.Hash"/> of the chart's file.</param>
    /// <param name="Md5">The MD5 of that file as 32 hexadecimal digits, or null when the library does not hold it.</param>
    /// <param name="Difficulty">The name of the difficulty, possibly empty.</param>
    /// <param name="Keys">The number of keys, or null when the library does not hold a possible one.</param>
    public sealed record LazerChart(string Hash, string? Md5, string Difficulty, int? Keys);

    /// <summary>
    /// One set of the library. A set without an osu!mania chart is listed without its files: its ID and hash are only there to
    /// tell later that it has not changed.
    /// </summary>
    /// <param name="Hash">
    /// Changes with the set's charts, but not when only its music or a picture is replaced under the same name. Empty when the
    /// library holds no proper one; such a set is read again each time.
    /// </param>
    /// <param name="OnlineId">The set's number on osu!'s website, or null.</param>
    public sealed record LazerSet(
        Guid Id, string Hash, int? OnlineId, DateTimeOffset Added, IReadOnlyList<LazerChart> Charts, IReadOnlyList<LazerFile> Files);

    /// <summary>What one reading of the library found. Sets that osu! deletes or hides are not part of the library.</summary>
    /// <param name="Changed">The sets that are new or have another hash than the caller knew.</param>
    /// <param name="Gone">The IDs the caller knew that are no longer in the library.</param>
    /// <param name="Total">How many sets the library holds, changed or not.</param>
    /// <param name="LeftOut">Sets, charts and files left out because no song can have what the library says of them.</param>
    public sealed record LazerSongs(IReadOnlyList<LazerSet> Changed, IReadOnlyList<Guid> Gone, int Total, int LeftOut);

    /// <summary>
    /// What a set may hold. The library belongs to another program and can be damaged or made on purpose, so the process that
    /// reads it writes nothing else, and the game accepts nothing else from that process.
    /// </summary>
    internal static class LazerRules
    {
        public const int MaxChartsPerSet = 1_000;
        public const int MaxFilesPerSet = 20_000;
        public const int MaxNameLength = 1_000;

        private const int MaxKeys = 18;

        public static bool IsSha256(string? text) => IsHex(text, 64);

        public static bool IsMd5(string? text) => IsHex(text, 32);

        /// <summary>Whether a song can call a file so: a relative name that stays inside the song.</summary>
        public static bool IsFileName(string? name) =>
            IsText(name) && name!.Length > 0 && !name.Contains('\\')
            && !(name.Length >= 2 && char.IsLetter(name[0]) && name[1] == ':')
            && name.Split('/').All(part => part.Length > 0 && part != "." && part != "..");

        public static bool IsText(string? text) => text != null && text.Length <= MaxNameLength && !text.Any(char.IsControl);

        public static bool IsKeyCount(double keys) => keys >= 1 && keys <= MaxKeys && keys == Math.Floor(keys);

        public static bool IsProper(LazerSet set) =>
            (set.Hash.Length == 0 || IsSha256(set.Hash))
            && set.OnlineId is null or > 0
            && set.Charts.Count <= MaxChartsPerSet && set.Charts.All(IsProper)
            && set.Files.Count <= MaxFilesPerSet && set.Files.All(file => file != null && IsFileName(file.Name) && IsSha256(file.Hash));

        private static bool IsProper(LazerChart? chart) =>
            chart != null && IsSha256(chart.Hash) && (chart.Md5 == null || IsMd5(chart.Md5)) && IsText(chart.Difficulty)
            && (chart.Keys == null || IsKeyCount(chart.Keys.Value));

        private static bool IsHex(string? text, int length) => text?.Length == length && text.All(char.IsAsciiHexDigit);
    }
}
