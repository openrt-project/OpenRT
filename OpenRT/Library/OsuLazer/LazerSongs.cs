using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// One file of a set. The name is only what the song calls the file, and never a path; the file lies where its hash says
    /// (<see cref="LazerLocation.FileOf"/>).
    /// </summary>
    /// <param name="Name">The name inside the song, with '/' between folders. osu! looks names up without regard to case, and fails when two match.</param>
    /// <param name="Hash">The SHA-256 of the content, as 64 lowercase hexadecimal digits.</param>
    public sealed record LazerFile(string Name, string Hash);

    /// <summary>One osu!mania chart of a set.</summary>
    /// <param name="Hash">
    /// The <see cref="LazerFile.Hash"/> of the chart's file. Open it with <see cref="LazerLocation.FileOf"/>;
    /// <see cref="LazerSet.Files"/> may not list it.
    /// </param>
    /// <param name="Md5">The MD5 of that file as 32 lowercase hexadecimal digits, or null when the library does not hold it.</param>
    /// <param name="Difficulty">The name of the difficulty, possibly empty.</param>
    /// <param name="Keys">The number of keys, or null when the library does not hold a possible one.</param>
    public sealed record LazerChart(string Hash, string? Md5, string Difficulty, int? Keys);

    /// <summary>One set of the library, with one osu!mania chart at least.</summary>
    /// <param name="OnlineId">The set's number on osu!'s website, or null.</param>
    /// <param name="OnlineOffset">
    /// osu!'s correction of the set's timing, in milliseconds of real time at any speed of the song. With a positive one osu!
    /// plays every note that much later against the music, with a negative one earlier. 0 when the library holds none.
    /// </param>
    public sealed record LazerSet(
        Guid Id, int? OnlineId, short OnlineOffset, DateTimeOffset Added, IReadOnlyList<LazerChart> Charts, IReadOnlyList<LazerFile> Files)
    {
        /// <summary>
        /// The SHA-256 of everything said here, as 64 hexadecimal digits, worked out at each call. Two sets have the same mark only
        /// when they say the same. osu!'s own hash of a set would not do, because it stays when music or a picture is replaced.
        /// </summary>
        public string ComputeMark()
        {
            // The writer puts its length before each text, so no two contents give the same bytes.
            using var content = new MemoryStream();
            using var writer = new BinaryWriter(content);
            writer.Write(Id.ToByteArray());
            writer.Write(OnlineId ?? 0);
            writer.Write(OnlineOffset);
            writer.Write(Added.UtcTicks);
            writer.Write(Charts.Count);
            foreach (LazerChart chart in Charts)
            {
                writer.Write(chart.Hash);
                writer.Write(chart.Md5 ?? "");
                writer.Write(chart.Difficulty);
                writer.Write(chart.Keys ?? 0);
            }
            writer.Write(Files.Count);
            foreach (LazerFile file in Files)
            {
                writer.Write(file.Name);
                writer.Write(file.Hash);
            }
            writer.Flush();
            return Convert.ToHexStringLower(SHA256.HashData(content.GetBuffer().AsSpan(0, (int)content.Length)));
        }

        /// <summary>
        /// Derives the non-zero 64-bit <c>map_sets.stamp</c> stored in SQLite from a 64-character hex mark returned by
        /// <see cref="ComputeMark"/> (or a 16-character stamp hex prefix).
        /// </summary>
        internal static long StampOf(string mark)
        {
            Span<byte> prefix = stackalloc byte[8];
            Convert.FromHexString(mark.AsSpan(0, 16), prefix, out _, out _);
            long stamp = BinaryPrimitives.ReadInt64LittleEndian(prefix);
            return stamp == 0 ? 1L : stamp;
        }

        /// <summary>Formats a non-zero <c>map_sets.stamp</c> back as the 16-character lowercase hex mark prefix.</summary>
        internal static string StampToHex(long stamp)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, stamp);
            return Convert.ToHexStringLower(bytes);
        }
    }

    /// <summary>What one reading of the library found. Sets that osu! deletes or hides, or that have no osu!mania chart, are not part of it.</summary>
    /// <param name="Changed">The sets that are new or have another mark than the caller knew.</param>
    /// <param name="Gone">
    /// The IDs the caller knew that are no longer listed. Such a set can still be in osu!'s library: hidden, without an osu!mania
    /// chart, or left out.
    /// </param>
    /// <param name="Total">How many sets with an osu!mania chart the library holds, changed or not.</param>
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
            set.OnlineId is null or > 0
            && set.Charts.Count is > 0 and <= MaxChartsPerSet && set.Charts.All(IsProper)
            && set.Files.Count <= MaxFilesPerSet && set.Files.All(file => file != null && IsFileName(file.Name) && IsSha256(file.Hash));

        private static bool IsProper(LazerChart? chart) =>
            chart != null && IsSha256(chart.Hash) && (chart.Md5 == null || IsMd5(chart.Md5)) && IsText(chart.Difficulty)
            && (chart.Keys == null || IsKeyCount(chart.Keys.Value));

        private static bool IsHex(string? text, int length) => text?.Length == length && text.All(char.IsAsciiHexDigitLower);
    }
}
