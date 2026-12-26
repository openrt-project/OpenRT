using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenRT.Formats;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// The names the server gives a map's files, and the name the map gets in the library. A name is safe when no system
    /// reads it as anything but a file inside the map's own folder.
    /// </summary>
    public static class MapNames
    {
        private const int MaxStemBytes = 120;

        private static readonly HashSet<string> Devices = new(
            new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
                .Concat("0123456789\u00b9\u00b2\u00b3".SelectMany(n => new[] { "COM" + n, "LPT" + n })),
            StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether all of <paramref name="names"/> can lie in one folder on every system: each is a relative path with <c>/</c>
        /// between folders, without <c>..</c>, a drive or stream colon, a backslash, a control character, a part that ends in a
        /// dot or space, or a device name of Windows; and no two of them, folders included, differ only in case, nor is one of
        /// them also a folder of another.
        /// </summary>
        public static bool AreSafe(IEnumerable<string> names)
        {
            var spelled = new Dictionary<string, (string Spelling, bool Folder)>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                if (!IsSafe(name)) return false;
                for (int slash = name.IndexOf('/'); ; slash = name.IndexOf('/', slash + 1))
                {
                    bool folder = slash >= 0;
                    string path = folder ? name[..slash] : name;
                    if (spelled.TryGetValue(path, out var earlier))
                    {
                        // The same file twice, the same folder spelled two ways, and a file that is also a folder.
                        if (!folder || !earlier.Folder || earlier.Spelling != path) return false;
                    }
                    else spelled[path] = (path, folder);
                    if (!folder) break;
                }
            }
            return true;
        }

        private static bool IsSafe(string name)
        {
            if (string.IsNullOrEmpty(name) || Encoding.UTF8.GetByteCount(name) > PackageArchive.MaxEntryNameBytes) return false;
            if (name.Any(c => c == '\\' || c == ':' || char.IsControl(c))) return false;
            // An empty part stands for a name that starts or ends in a slash, or holds two in a row.
            return name.Split('/').All(part => part.Length > 0 && !part.EndsWith('.') && !part.EndsWith(' ')
                && !Devices.Contains(part.Split('.')[0].TrimEnd(' ')));
        }

        /// <summary>
        /// The name of a downloaded map's file without its ending: artist and title, cut to fit, and the map's number, which
        /// keeps two maps of one song apart.
        /// </summary>
        public static string FileStem(string artist, string title, long number)
        {
            string suffix = " [" + number.ToString(CultureInfo.InvariantCulture) + "]";
            var kept = new StringBuilder();
            int bytes = 0;
            foreach (Rune rune in $"{artist} - {title}".EnumerateRunes())
            {
                Rune written = Rune.IsControl(rune) || (rune.IsAscii && "<>:\"/\\|?*".Contains((char)rune.Value)) ? new Rune('_') : rune;
                if (bytes + written.Utf8SequenceLength > MaxStemBytes) break;
                bytes += written.Utf8SequenceLength;
                kept.Append(written.ToString());
            }
            string stem = kept.ToString().Trim(' ', '.', '-');
            if (stem.Length == 0) return "map" + suffix;
            if (Devices.Contains(stem.Split('.')[0].TrimEnd(' '))) stem = "_" + stem;
            return stem + suffix;
        }
    }
}
