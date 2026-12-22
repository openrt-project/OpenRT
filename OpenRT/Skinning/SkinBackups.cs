using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace OpenRT.Skinning
{
    /// <summary>One saved copy of a skin's skin.json: where it is and when it was taken (UTC).</summary>
    public sealed record SkinBackup(string Path, DateTime TakenUtc);

    /// <summary>
    /// The copies of skin.json the skin editor keeps in a <c>.history</c> folder inside the skin's folder, so a skin can be
    /// brought back after an edit the player regrets. The file names carry the time, so listing needs no extra index.
    /// </summary>
    public static class SkinBackups
    {
        public const string FolderName = ".history";

        /// <summary>How many copies a skin keeps; older ones are deleted when a new one is made.</summary>
        public const int Keep = 20;

        private const string Prefix = "skin-";
        private const string Extension = ".json";
        private const string TimeFormat = "yyyyMMdd'T'HHmmssfff'Z'";

        /// <summary>The folder that holds <paramref name="skinFolder"/>'s copies.</summary>
        public static string FolderOf(string skinFolder) => Path.Combine(skinFolder, FolderName);

        /// <summary>
        /// Copies <paramref name="skinFolder"/>'s skin.json into its history folder under a name made from
        /// <paramref name="takenUtc"/>, then deletes all but the newest <see cref="Keep"/> copies. Returns the copy, or null
        /// when the skin has no skin.json. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>
        /// when the copy cannot be made.
        /// </summary>
        public static SkinBackup? Create(string skinFolder, DateTime takenUtc)
        {
            string source = Path.Combine(skinFolder, SkinFile.FileName);
            if (!File.Exists(source)) return null;

            string history = FolderOf(skinFolder);
            Directory.CreateDirectory(history);

            // Two copies in the same millisecond would share a name; the later one takes the next free millisecond.
            var time = DateTime.SpecifyKind(takenUtc, DateTimeKind.Utc);
            string target = PathOf(history, time);
            while (File.Exists(target))
            {
                time = time.AddMilliseconds(1);
                target = PathOf(history, time);
            }
            File.Copy(source, target);

            Prune(skinFolder);
            return new SkinBackup(target, time);
        }

        /// <summary>The copies of <paramref name="skinFolder"/>, newest first; files in the history folder that are not copies are ignored.</summary>
        public static IReadOnlyList<SkinBackup> List(string skinFolder)
        {
            string history = FolderOf(skinFolder);
            if (!Directory.Exists(history)) return Array.Empty<SkinBackup>();

            var copies = new List<SkinBackup>();
            foreach (string path in Directory.GetFiles(history, Prefix + "*" + Extension))
            {
                string stem = Path.GetFileNameWithoutExtension(path)[Prefix.Length..];
                if (DateTime.TryParseExact(stem, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var taken))
                {
                    copies.Add(new SkinBackup(path, taken));
                }
            }
            return copies.OrderByDescending(c => c.TakenUtc).ToList();
        }

        private static string PathOf(string history, DateTime time) =>
            Path.Combine(history, Prefix + time.ToString(TimeFormat, CultureInfo.InvariantCulture) + Extension);

        private static void Prune(string skinFolder)
        {
            var copies = List(skinFolder);
            foreach (var old in copies.Skip(Keep)) File.Delete(old.Path);
        }
    }
}
