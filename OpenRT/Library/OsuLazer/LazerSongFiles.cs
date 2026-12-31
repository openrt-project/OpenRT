using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// The files of one song of an osu!lazer library: what the song calls each, and where it lies. It is all that is needed to
    /// open the song, so a song that is remembered needs no look at osu!'s database. It never changes and may be used from
    /// several threads. The names are kept in as few bytes as they are stored in, because a library has many thousands.
    /// </summary>
    public sealed class LazerSongFiles
    {
        /// <summary><see cref="Beatmaps.BeatmapSet.SourceKind"/> of a song of an osu!lazer library.</summary>
        public const int SourceKind = 4;

        private const string ChartExtension = ".osu";
        private const int HashBytes = SHA256.HashSizeInBytes;

        // For each file the length of its name, the name in UTF-8 and the SHA-256 of its content.
        private readonly byte[] packed;

        /// <param name="library">osu!'s folder, as <see cref="LazerLocation.Folder"/> gives it.</param>
        public LazerSongFiles(string library, LazerSet set) : this(library, set.Id, set.Added.UtcDateTime, Pack(set.Files)) { }

        private LazerSongFiles(string library, Guid id, DateTime addedUtc, byte[] packed)
        {
            Library = library;
            Id = id;
            AddedUtc = addedUtc;
            this.packed = packed;
        }

        /// <summary>osu!'s folder.</summary>
        public string Library { get; }

        /// <summary>osu!'s ID of the set.</summary>
        public Guid Id { get; }

        /// <summary>When the song was added to osu!.</summary>
        public DateTime AddedUtc { get; }

        /// <summary>
        /// What names the song's place among all songs: a path below osu!'s folder, so that it goes and comes with the folder. No
        /// file or folder lies there.
        /// </summary>
        public string Place => PlaceOf(Library, Id);

        public static string PlaceOf(string library, Guid id) => Path.Combine(library, id.ToString("D"));

        /// <summary>The set a <see cref="Place"/> names, or null when it is no such place.</summary>
        public static Guid? IdOf(string place) => Guid.TryParseExact(Path.GetFileName(place), "D", out Guid id) ? id : null;

        /// <summary>The list as it is stored.</summary>
        internal ReadOnlyMemory<byte> Packed => packed;

        /// <summary>The files of the song at <paramref name="place"/> from what was stored of them; null when that is damaged or empty.</summary>
        internal static LazerSongFiles? Restore(string place, long addedTicks, byte[]? packed)
        {
            if (packed is not { Length: > 0 } || IdOf(place) is not { } id || Path.GetDirectoryName(place) is not { Length: > 0 } library) return null;
            if (addedTicks < 0 || addedTicks > DateTime.MaxValue.Ticks) return null;
            int at = 0;
            while (Next(packed, ref at, out _, out _))
            {
            }
            return at == packed.Length ? new LazerSongFiles(library, id, new DateTime(addedTicks, DateTimeKind.Utc), packed) : null;
        }

        /// <summary>Every file, in osu!'s order.</summary>
        public IReadOnlyList<LazerFile> List()
        {
            var files = new List<LazerFile>();
            int at = 0;
            while (Next(packed, ref at, out var name, out var hash))
                files.Add(new LazerFile(Encoding.UTF8.GetString(name), Convert.ToHexStringLower(hash)));
            return files;
        }

        /// <summary>Opens the song's files for reading, by the names the song gives them.</summary>
        public ISongFiles Open() => SongFiles.OpenListed(List().Select(file => (file.Name, LazerLocation.FileOf(Library, file.Hash))));

        /// <summary>The path of the file the song calls exactly <paramref name="name"/>, or null when there is none.</summary>
        public string? PathOf(string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            byte[] wanted = Encoding.UTF8.GetBytes(name);
            int at = 0;
            while (Next(packed, ref at, out var called, out var hash))
            {
                if (called.SequenceEqual(wanted)) return LazerLocation.FileOf(Library, Convert.ToHexStringLower(hash));
            }
            return null;
        }

        /// <summary>What the song calls the file at <paramref name="path"/>, or null when it is none of its files.</summary>
        public string? NameOf(string? path)
        {
            string wanted = Path.GetFileName(path) ?? "";
            int at = 0;
            while (Next(packed, ref at, out var name, out var hash))
            {
                if (Convert.ToHexStringLower(hash) == wanted) return Encoding.UTF8.GetString(name);
            }
            return null;
        }

        /// <summary>The paths of the chart files, those of other modes included.</summary>
        public IEnumerable<string> ChartPaths() =>
            List().Where(file => IsChart(file.Name)).Select(file => LazerLocation.FileOf(Library, file.Hash));

        /// <summary>
        /// The size and a mark of the chart files that are there now, in place of the write time a folder has: a file with a hash
        /// for its name never changes, so the hashes say whether the charts are the same. (0, 0) when none is there.
        /// </summary>
        internal (long Length, long Mark) ChartStamp()
        {
            long length = 0;
            using var hashes = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (string path in ChartPaths())
            {
                var file = new FileInfo(path);
                if (!file.Exists) continue;
                length += file.Length;
                hashes.AppendData(Convert.FromHexString(file.Name));
            }
            return length == 0 ? (0, 0) : (length, BinaryPrimitives.ReadInt64LittleEndian(hashes.GetHashAndReset()) & long.MaxValue);
        }

        // As in osu!, a chart in a folder inside the song is none of its difficulties.
        private static bool IsChart(string name) => !name.Contains('/') && name.EndsWith(ChartExtension, StringComparison.OrdinalIgnoreCase);

        private static byte[] Pack(IReadOnlyList<LazerFile> files)
        {
            using var packed = new MemoryStream();
            using var writer = new BinaryWriter(packed);
            foreach (LazerFile file in files)
            {
                byte[] name = Encoding.UTF8.GetBytes(file.Name);
                writer.Write(checked((ushort)name.Length));
                writer.Write(name);
                writer.Write(Convert.FromHexString(file.Hash));
            }
            writer.Flush();
            return packed.ToArray();
        }

        /// <summary>Takes the file at <paramref name="at"/> and moves on; false, without moving, where no whole one is left.</summary>
        private static bool Next(ReadOnlySpan<byte> packed, ref int at, out ReadOnlySpan<byte> name, out ReadOnlySpan<byte> hash)
        {
            name = hash = default;
            if (packed.Length - at < sizeof(ushort)) return false;
            int length = BinaryPrimitives.ReadUInt16LittleEndian(packed[at..]);
            int start = at + sizeof(ushort);
            if (length == 0 || packed.Length - start < length + HashBytes) return false;
            name = packed.Slice(start, length);
            hash = packed.Slice(start + length, HashBytes);
            at = start + length + HashBytes;
            return true;
        }
    }
}
