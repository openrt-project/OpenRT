using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;

namespace OpenRT.Skinning
{
    /// <summary>
    /// Where a skin archive (<c>.rts</c> or <c>.zip</c>) is unpacked and how much it may hold. Ordinary zip tools make these,
    /// so the entry rules of <see cref="PackageArchive"/> do not fit them; its size limit does.
    /// </summary>
    internal static class SkinArchive
    {
        private const int MaxEntries = 10_000;
        private const int MaxFolderNameFromSkin = 60;
        private const string NamelessFolder = "skin";

        // Windows takes these for devices, with any extension, so no folder can have such a name there.
        private static readonly HashSet<string> WindowsDevices = new(
            new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }
                .Concat(new[] { "COM", "LPT" }.SelectMany(port => "0123456789\u00B9\u00B2\u00B3".Select(number => port + number))),
            StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The name of the folder directly inside Skins/ that <paramref name="archivePath"/> is unpacked into: the file's
        /// name, else the name of the skin inside it, else <c>skin</c>.
        /// </summary>
        /// <exception cref="InvalidDataException">The file has no usable name and is no readable archive.</exception>
        internal static string FolderName(string archivePath) =>
            CleanFolderName(Path.GetFileNameWithoutExtension(archivePath), OperatingSystem.IsWindows())
                ?? FolderNameFromSkin(archivePath)
                ?? NamelessFolder;

        /// <summary>
        /// <paramref name="name"/> as the name of one folder, or null when nothing but dots and blanks is left of it. With
        /// <paramref name="windows"/> the rules of Windows apply too, so that the system has nothing left to drop or to read
        /// otherwise. A name that a folder can have comes back unchanged.
        /// </summary>
        internal static string? CleanFolderName(string name, bool windows)
        {
            string cleaned = new(name
                .Select(ch => ch is '/' or '\0' || (windows && (ch < ' ' || "<>:\"\\|?*".Contains(ch))) ? '_' : ch)
                .ToArray());
            if (windows) cleaned = cleaned.TrimEnd('.', ' ');
            if (cleaned.All(ch => ch == '.' || char.IsWhiteSpace(ch))) return null;
            return windows && WindowsDevices.Contains(cleaned.Split('.')[0].TrimEnd(' ')) ? "_" + cleaned : cleaned;
        }

        /// <summary>
        /// Whether <paramref name="name"/>, as an archive or a skin file writes it, starts at a root or at a drive. Read from
        /// the text alone, so the answer is the same on every system.
        /// </summary>
        internal static bool IsRooted(string name) =>
            name is ['/' or '\\', ..] || (name.Length > 1 && name[1] == ':' && char.IsAsciiLetter(name[0]));

        /// <summary>
        /// Unpacks <paramref name="archivePath"/> into <paramref name="folder"/>, over what is there. Returns why nothing was
        /// written, or null when the archive is unpacked. An unpack that fails leaves no new folder behind.
        /// </summary>
        internal static string? Unpack(string archivePath, string folder)
        {
            using var zip = ZipFile.OpenRead(archivePath);
            if (Refusal(zip) is { } refusal) return refusal;

            bool existed = Directory.Exists(folder);
            bool unpacked = false;
            try
            {
                Directory.CreateDirectory(folder);
                zip.ExtractToDirectory(folder, overwriteFiles: true);
                unpacked = true;
            }
            finally
            {
                if (!unpacked && !existed) Remove(folder);
            }
            return null;
        }

        /// <summary>
        /// Why <paramref name="zip"/> may not be unpacked, or null. Only the archive's list of entries is read, which is
        /// enough: .NET unpacks no compressed entry past the size the list states.
        /// </summary>
        internal static string? Refusal(ZipArchive zip)
        {
            // A stand-in for the skin's folder, with a name no entry holds.
            string root = Path.GetFullPath(Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
            long left = PackageArchive.MaxUnpackedBytes;
            int count = 0;
            foreach (var entry in zip.Entries)
            {
                // A folder counts again for every file in it, so this is never less than what lands on disk.
                count += 1 + entry.FullName.Count(ch => ch is '/' or '\\');
                if (count > MaxEntries) return "too many files";

                if (IsRooted(entry.FullName)
                    || !Path.GetFullPath(Path.Combine(root, entry.FullName)).StartsWith(root, StringComparison.Ordinal))
                    return "a file outside the skin";

                // An archive can state another size than it holds, and which one a read goes by is up to the runtime.
                long size = Math.Max(entry.Length, entry.CompressedLength);
                if (size > left) return "too large";
                left -= size;
            }
            return null;
        }

        // The name comes from inside the archive and names no folder yet, so it follows the rules of Windows everywhere.
        private static string? FolderNameFromSkin(string archivePath)
        {
            using var zip = ZipFile.OpenRead(archivePath);
            // The larger of the two sizes counts, as for the whole archive.
            if (zip.GetEntry(SkinFile.FileName) is not { } entry
                || Math.Max(entry.Length, entry.CompressedLength) > OrtsPackage.MaxSkinJsonBytes) return null;

            try
            {
                using var reader = new StreamReader(entry.Open());
                if (JObject.Parse(reader.ReadToEnd())["name"] is not JValue { Value: string name }) return null;

                if (name.Length > MaxFolderNameFromSkin)
                    name = name[..(char.IsHighSurrogate(name[MaxFolderNameFromSkin - 1]) ? MaxFolderNameFromSkin - 1 : MaxFolderNameFromSkin)];
                return CleanFolderName(name, windows: true);
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"[WARN] ERR_SKIN_NAME_UNREADABLE: {archivePath}: {ex.Message}");
                return null;
            }
        }

        private static void Remove(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_SKIN_ARCHIVE_CLEANUP_FAILED: {folder}: {ex.Message}");
            }
        }
    }
}
