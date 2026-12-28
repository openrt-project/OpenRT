using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Library;

namespace OpenRT.Formats
{
    /// <summary>One hit sound file a map brings: the name notes choose it by, and where it is.</summary>
    /// <param name="Name">The file name without its extension, such as <c>soft-hitclap2</c>.</param>
    /// <param name="Extension">The extension with its dot: <c>.wav</c>, <c>.ogg</c> or <c>.mp3</c>.</param>
    public sealed record HitSoundFile(string Name, string Extension, SongFile File);

    /// <summary>
    /// Which files of a map are hit sounds, by the rules of Rhythm Typer: a set (<c>normal</c>, <c>soft</c>,
    /// <c>drum</c>) and a sound (<c>hitnormal</c>, <c>hitclap</c>, <c>hitwhistle</c>, <c>hitfinish</c>, or
    /// <c>sliderslide</c> for the loop of a hold), a number after the sound for the map's own variants, in any folder below
    /// <see cref="Folder"/> (an <c>.ortm</c> package keeps them directly in it). A name is only ever compared with these,
    /// never used as a path of its own.
    /// </summary>
    public static class HitSoundFiles
    {
        /// <summary>The folder of a map that holds its hit sounds.</summary>
        public const string Folder = "hitsounds/";

        /// <summary>The most hit sound files of one map that are used, as many as Rhythm Typer takes files of a whole map.</summary>
        public const int MaxFiles = 2_000;

        public const long MaxFileBytes = 16L * 1024 * 1024;

        /// <summary>
        /// A file below this many bytes is one its mapper wants unheard, as in Rhythm Typer. Its size alone says so, whatever it
        /// holds.
        /// </summary>
        public const int SilentBelowBytes = 100;

        /// <summary>The most bytes the hit sound files of one map may hold together.</summary>
        public const long MaxTotalBytes = 200L * 1024 * 1024;

        public const string HitNormal = "hitnormal";
        public const string Loop = "sliderslide";

        public static readonly IReadOnlyList<string> Sets = new[] { "normal", "soft", "drum" };

        public static readonly IReadOnlyList<string> Sounds = new[] { HitNormal, "hitclap", "hitwhistle", "hitfinish" };

        // In the order of preference when a map has one sound in several formats.
        private static readonly string[] Extensions = { ".wav", ".ogg", ".mp3" };

        // Nine digits keep a number within an int.
        private const int MaxNumberDigits = 9;

        /// <summary>The name of the file that holds <paramref name="sound"/> of <paramref name="set"/>; 0 is the unnumbered one.</summary>
        public static string NameOf(string set, string sound, int number = 0) =>
            number > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{set}-{sound}{number}") : $"{set}-{sound}";

        /// <summary>Whether <paramref name="name"/>, a file name without its extension, is one a note can ask for.</summary>
        public static bool IsName(string name)
        {
            int dash = name.IndexOf('-');
            if (dash < 0 || !Sets.Contains(name[..dash])) return false;
            string rest = name[(dash + 1)..];
            if (rest == Loop) return true;
            foreach (string sound in Sounds)
            {
                if (!rest.StartsWith(sound, StringComparison.Ordinal)) continue;
                string number = rest[sound.Length..];
                return number.Length == 0
                    || (number.Length <= MaxNumberDigits && number[0] != '0' && number.All(char.IsAsciiDigit));
            }
            return false;
        }

        /// <summary>
        /// The hit sound files among <paramref name="files"/> below <paramref name="folder"/> (with its closing slash, or
        /// empty for all of them), one for each name, in the order of their names. A file over <see cref="MaxFileBytes"/>,
        /// and whatever goes past <see cref="MaxFiles"/> or <see cref="MaxTotalBytes"/>, is left out.
        /// </summary>
        /// <param name="leftOut">How many sounds have a file that is left out for its size or for the number of files.</param>
        public static IReadOnlyList<HitSoundFile> Find(ISongFiles files, string folder, out int leftOut) =>
            Find(files, folder, foldersBelow: true, out leftOut);

        /// <summary>
        /// <see cref="Find(ISongFiles, string, out int)"/> for a Rhythm Typer map, whose files can sit in a folder inside its
        /// archive, beside its <c>meta.json</c>.
        /// </summary>
        public static IReadOnlyList<HitSoundFile> FindInMap(ISongFiles map, out int leftOut)
        {
            ArgumentNullException.ThrowIfNull(map);
            string meta = (map.Find("meta.json") ?? map.FindByFileName("meta.json"))?.Name ?? "meta.json";
            return Find(map, meta[..^"meta.json".Length] + Folder, out leftOut);
        }

        /// <summary>
        /// <see cref="Find(ISongFiles, string, out int)"/> for an <c>.ortm</c> package, in which only an entry directly in
        /// <see cref="Folder"/> is a hit sound (docs/formats/ortm.md).
        /// </summary>
        public static IReadOnlyList<HitSoundFile> FindInPackage(ISongFiles package, out int leftOut) =>
            Find(package, Folder, foldersBelow: false, out leftOut);

        private static IReadOnlyList<HitSoundFile> Find(ISongFiles files, string folder, bool foldersBelow, out int leftOut)
        {
            ArgumentNullException.ThrowIfNull(files);
            var found = new SortedDictionary<string, (int Rank, string Entry)>(StringComparer.Ordinal);
            foreach (string entry in files.Names)
            {
                if (!entry.StartsWith(folder, StringComparison.Ordinal)) continue;
                string file = foldersBelow ? entry[(entry.LastIndexOf('/') + 1)..] : entry[folder.Length..];
                int dot = file.LastIndexOf('.');
                if (dot < 0) continue;
                int rank = Array.IndexOf(Extensions, file[dot..]);
                string name = file[..dot];
                if (rank < 0 || !IsName(name)) continue;
                if (!found.TryGetValue(name, out var held) || rank < held.Rank) found[name] = (rank, entry);
            }

            var kept = new List<HitSoundFile>(Math.Min(found.Count, MaxFiles));
            long total = 0;
            leftOut = 0;
            foreach (var (name, (rank, entry)) in found)
            {
                if (kept.Count == MaxFiles || files.Find(entry) is not { } file)
                {
                    leftOut++;
                    continue;
                }
                long length = file.Length;
                if (length > MaxFileBytes || length > MaxTotalBytes - total)
                {
                    leftOut++;
                    continue;
                }
                total += length;
                kept.Add(new HitSoundFile(name, Extensions[rank], file));
            }
            return kept;
        }
    }
}
