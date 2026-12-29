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

        /// <summary>The library where osu! puts it on this system, or where its settings there say it was moved to.</summary>
        /// <param name="known">
        /// The folder it was in before. It is looked at first, and when it is not there the library is away, unless osu!'s settings
        /// say that it was moved. A library found in a usual place instead could be another, older one.
        /// </param>
        public static LazerLocation Find(string? known = null) =>
            Find(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), known);

        internal static LazerLocation Find(Func<string, string?> environment, bool windows, string home, string? known = null)
        {
            LazerLocation before = known == null ? Nowhere : In(known, known: true);
            if (before.Presence == LazerPresence.Found) return before;
            foreach (string folder in UsualFolders(environment, windows, home))
            {
                // A library that was moved to a drive that is away counts too: the next place may hold another, older one.
                LazerLocation there = Look(folder);
                if (there.Presence == LazerPresence.None || (known != null && there == new LazerLocation(LazerPresence.Found, folder))) continue;
                return there with { Folder = there.Folder ?? known };
            }
            return before;
        }

        /// <summary>The library in a folder the player named, or where osu!'s settings in that folder say it was moved to.</summary>
        /// <param name="known">Whether a library was in the folder before, so that one that is missing now is away.</param>
        public static LazerLocation In(string folder, bool known = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
            // With a separator at its end, a link would be taken for the folder it leads to.
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            LazerLocation there = Look(folder);
            return there.Presence == LazerPresence.None && (known || !Directory.Exists(folder))
                ? new LazerLocation(LazerPresence.Away, folder)
                : there with { Folder = there.Folder ?? (there.Presence == LazerPresence.Away ? folder : null) };
        }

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

        private static LazerLocation Look(string folder)
        {
            try
            {
                string? moved = MovedTo(Path.Combine(folder, PointerName));
                if (HoldsLibrary(moved ?? folder)) return new LazerLocation(LazerPresence.Found, moved ?? folder);
                return moved == null && !LeadsNowhere(new DirectoryInfo(folder)) && !LeadsNowhere(new FileInfo(Path.Combine(folder, DatabaseName)))
                    ? Nowhere
                    : new LazerLocation(LazerPresence.Away, moved ?? folder);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                // The library may be somewhere else, so one in this folder could be the wrong one.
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

        /// <summary>The folder osu!'s settings file names, read as osu! reads it, or null when there is no file or it names none.</summary>
        private static string? MovedTo(string pointer)
        {
            if (!File.Exists(pointer)) return null;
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
            return moved;
        }
    }
}
