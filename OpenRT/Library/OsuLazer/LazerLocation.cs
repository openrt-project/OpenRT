using System;
using System.IO;
using OpenRT.Startup;

namespace OpenRT.Library.OsuLazer
{
    public enum LazerPresence
    {
        /// <summary>The library is there.</summary>
        Found,

        /// <summary>Nothing says that there is one.</summary>
        None,

        /// <summary>There is one, but it is not there now, as when its drive is unplugged.</summary>
        Away
    }

    /// <summary>
    /// Where osu!lazer keeps its library: the folder with its database <c>client.realm</c> and its <c>files</c>. Looking for it
    /// only reads, and asks the disk, so a drive or a network folder that answers slowly holds the caller up.
    /// </summary>
    /// <param name="Folder">The folder; where it should be when it is <see cref="LazerPresence.Away"/> and that is known.</param>
    public sealed record LazerLocation(LazerPresence Presence, string? Folder)
    {
        public const string DatabaseName = "client.realm";

        private const string PointerName = "storage.ini";
        private const string PointerKey = "FullPath";
        private const long MaxPointerBytes = 64 * 1024;

        private static readonly LazerLocation Nowhere = new(LazerPresence.None, null);

        /// <summary>
        /// osu!'s own library: where osu! puts it on this system, or where its settings there say it is. A folder the player named
        /// goes through <see cref="In"/> instead.
        /// </summary>
        /// <param name="known">
        /// The folder this method found the library in before; blank counts as none. osu! writes its settings only when the player
        /// chooses a place, so they decide first, also when they name the usual one or nothing. Without them the library is in the
        /// known folder or away, because one in another usual place could be an older one.
        /// </param>
        public static LazerLocation Find(string? known = null) =>
            Find(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), known);

        internal static LazerLocation Find(Func<string, string?> environment, bool windows, string home, string? known = null)
        {
            if (string.IsNullOrWhiteSpace(known)) known = null;
            if (known != null && !IsImpossible(known)) known = FullPath(known);
            foreach (string folder in UsualFolders(environment, windows, home))
            {
                // A library that was moved to a drive that is away counts too: the next place may hold another, older one.
                LazerLocation there = Look(folder, out bool settings);
                if (there.Presence != LazerPresence.None && (known == null || settings || FullPath(folder) == known))
                    return there with { Folder = there.Folder ?? known };
            }
            return known == null ? Nowhere : In(known, known: true);
        }

        /// <summary>The library in a folder the player named, or where osu!'s settings in that folder say it was moved to.</summary>
        /// <param name="known">Whether a library was in the folder before, so that one that is missing now is away.</param>
        public static LazerLocation In(string folder, bool known = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            if (IsImpossible(folder)) return new LazerLocation(LazerPresence.Away, folder);
            folder = FullPath(folder);
            LazerLocation there = Look(folder, out _);
            return there.Presence == LazerPresence.None && (known || !Directory.Exists(folder))
                ? new LazerLocation(LazerPresence.Away, folder)
                : there with { Folder = there.Folder ?? (there.Presence == LazerPresence.Away ? folder : null) };
        }

        // No system has a folder with such a name, and asking for its full path throws.
        private static bool IsImpossible(string folder) => folder.Contains('\0');

        // With a separator at its end, a link would be taken for the folder it leads to.
        private static string FullPath(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        /// <summary>The path of the file with <paramref name="hash"/> in the library in <paramref name="folder"/>.</summary>
        /// <exception cref="ArgumentException"><paramref name="hash"/> is not a SHA-256.</exception>
        public static string FileOf(string folder, string hash)
        {
            if (!LazerRules.IsSha256(hash)) throw new ArgumentException("ERR_OSU_LAZER_HASH: not 64 hexadecimal digits", nameof(hash));
            return Path.Combine(folder, "files", hash[..1], hash[..2], hash);
        }

        private static string[] UsualFolders(Func<string, string?> environment, bool windows, string home)
        {
            string Base(string variable, params string[] otherwise) =>
                environment(variable) is { } path && Path.IsPathFullyQualified(path) ? path : Path.Combine([home, .. otherwise]);

            return windows
                ? [Path.Combine(Base("APPDATA", "AppData", "Roaming"), "osu")]
                : [Path.Combine(Base("XDG_DATA_HOME", ".local", "share"), "osu"), Path.Combine(home, ".var", "app", "sh.ppy.osu", "data", "osu")];
        }

        /// <param name="settings">Whether osu!'s settings are in the folder and could be read, whatever they say.</param>
        private static LazerLocation Look(string folder, out bool settings)
        {
            string pointer = Path.Combine(folder, PointerName);
            settings = File.Exists(pointer);
            try
            {
                string? moved = settings ? MovedTo(pointer) : null;
                if (HoldsLibrary(moved ?? folder)) return new LazerLocation(LazerPresence.Found, moved ?? folder);
                return moved == null && !LeadsNowhere(new DirectoryInfo(folder)) && !LeadsNowhere(new FileInfo(Path.Combine(folder, DatabaseName)))
                    ? Nowhere
                    : new LazerLocation(LazerPresence.Away, moved ?? folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                // The library may be somewhere else, so one in this folder could be the wrong one.
                settings = false;
                return new LazerLocation(LazerPresence.Away, null);
            }
        }

        private static bool HoldsLibrary(string folder) =>
            Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, DatabaseName))
            && !LeadsNowhere(new FileInfo(Path.Combine(folder, DatabaseName)));

        /// <summary>
        /// Whether this is a link whose goal is not there, as when its drive is unplugged. Except on Windows, the system is asked,
        /// because .NET misses a relative goal below a linked folder.
        /// </summary>
        private static bool LeadsNowhere(FileSystemInfo link) =>
            link.LinkTarget != null
            && (OperatingSystem.IsWindows() ? link.ResolveLinkTarget(returnFinalTarget: true) is not { Exists: true } : !RealPath.LeadsSomewhere(link.FullName));

        /// <summary>The folder osu!'s settings file names, read as osu! reads it, or null when it names none.</summary>
        private static string? MovedTo(string pointer)
        {
            using FileStream stream = SongFiles.OpenShared(pointer);
            if (stream.Length > MaxPointerBytes) throw new InvalidDataException("ERR_OSU_LAZER_POINTER: the file is too large");

            string? moved = null;
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                int equals = line.IndexOf('=');
                if (equals < 0 || line[0] == '#' || line[..equals].Trim() != PointerKey) continue;
                string path = line[(equals + 1)..].Trim();
                moved = path.Length == 0 ? null : path;
            }
            if (moved?.Contains('\0') == true) throw new InvalidDataException("ERR_OSU_LAZER_POINTER: the path is damaged");
            return moved;
        }
    }
}
