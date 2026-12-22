using System;
using System.IO;

namespace OpenRT.Configuration
{
    /// <summary>How <see cref="UserStorage.Resolve(string, Action{string})"/> chose the data folder.</summary>
    public enum StorageKind
    {
        /// <summary>The <c>OPENRT_DATA_DIR</c> environment variable names it.</summary>
        Override,

        /// <summary>A <c>portable.ini</c> file next to the program: the data lives beside it.</summary>
        Portable,

        /// <summary>A source checkout (<c>OpenRT.slnx</c> above the program): the repository root.</summary>
        Development,

        /// <summary>The platform's per-user data folder.</summary>
        User,

        /// <summary>No usable folder was found; the data lasts only until the temporary folder is cleaned.</summary>
        Temporary,

        /// <summary>A new empty folder made for one visual snapshot or performance run (<c>SnapshotDataFolder</c>).</summary>
        Snapshot
    }

    public sealed record StorageLocation(string Root, StorageKind Kind);

    /// <summary>
    /// Where the game keeps the player's files (<c>Beatmaps/</c>, <c>Cache/</c>, <c>Screenshots/</c>, <c>Skins/</c>,
    /// <c>library.json</c>): one folder for data, caches and settings, so it can be backed up or
    /// moved as a whole. Files shipped with the game (<c>Resources/</c>) stay next to the program, which may be a
    /// read-only mount (AppImage).
    /// </summary>
    public static class UserStorage
    {
        public const string OverrideVariable = "OPENRT_DATA_DIR";
        public const string PortableMarker = "portable.ini";
        public const string SolutionFile = "OpenRT.slnx";
        private const int MaxParentLevels = 5;

        /// <summary>The data folder for this process (see the overload for the order).</summary>
        public static StorageLocation Resolve(string programDirectory, Action<string>? report = null) =>
            Resolve(programDirectory, Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), report);

        /// <summary>
        /// The data folder for a program in <paramref name="programDirectory"/>; the first of these that can be
        /// created and written to wins, and is created:
        /// <list type="number">
        /// <item><c>OPENRT_DATA_DIR</c>, when it is an absolute path;</item>
        /// <item>the program's own folder, when <c>portable.ini</c> is next to the program;</item>
        /// <item>the root of a source checkout, the nearest folder above the program (up to five levels) holding <c>OpenRT.slnx</c>;</item>
        /// <item>the platform's per-user data folder (<see cref="UserDataDirectory"/>);</item>
        /// <item>a folder in the system's temporary folder.</item>
        /// </list>
        /// Candidates that cannot be used are reported as <c>ERR_STORAGE_*</c> warnings.
        /// </summary>
        public static StorageLocation Resolve(string programDirectory, Func<string, string?> environment, bool windows, bool macOS, string home, Action<string>? report = null)
        {
            report ??= Console.WriteLine;

            string? requested = environment(OverrideVariable);
            if (!string.IsNullOrWhiteSpace(requested))
            {
                if (!Path.IsPathRooted(requested))
                    report($"[WARN] ERR_STORAGE_OVERRIDE_RELATIVE: {OverrideVariable} must be an absolute path, ignoring '{requested}'");
                else if (Usable(requested, report))
                    return new StorageLocation(Path.GetFullPath(requested), StorageKind.Override);
            }

            if (File.Exists(Path.Combine(programDirectory, PortableMarker)) && Usable(programDirectory, report))
                return new StorageLocation(Path.GetFullPath(programDirectory), StorageKind.Portable);

            var dir = new DirectoryInfo(Path.GetFullPath(programDirectory));
            for (int level = 0; level <= MaxParentLevels && dir != null; level++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, SolutionFile)) && Usable(dir.FullName, report))
                    return new StorageLocation(dir.FullName, StorageKind.Development);
            }

            string user = UserDataDirectory(environment, windows, macOS, home);
            if (Usable(user, report))
                return new StorageLocation(user, StorageKind.User);

            string temporary = Path.Combine(Path.GetTempPath(), "openrt");
            report($"[WARN] ERR_STORAGE_TEMPORARY: no writable data folder; using {temporary}, which the system may clear");
            Directory.CreateDirectory(temporary);
            return new StorageLocation(temporary, StorageKind.Temporary);
        }

        /// <summary>
        /// The platform's per-user data folder for the game: <c>$XDG_DATA_HOME/openrt</c> on Linux and other Unix
        /// systems, <c>~/.local/share/openrt</c> when that variable is unset, empty or relative (XDG Base Directory
        /// Specification); <c>%LOCALAPPDATA%\OpenRT</c> on Windows, local rather than roaming because caches and charts
        /// run to gigabytes; <c>~/Library/Application Support/OpenRT</c> on macOS.
        /// </summary>
        public static string UserDataDirectory(Func<string, string?> environment, bool windows, bool macOS, string home)
        {
            if (windows)
            {
                string? local = environment("LOCALAPPDATA");
                return Path.Combine(IsAbsolute(local) ? local! : Path.Combine(home, "AppData", "Local"), "OpenRT");
            }
            if (macOS) return Path.Combine(home, "Library", "Application Support", "OpenRT");

            string? xdg = environment("XDG_DATA_HOME");
            return Path.Combine(IsAbsolute(xdg) ? xdg! : Path.Combine(home, ".local", "share"), "openrt");
        }

        private static bool IsAbsolute(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path);

        /// <summary>Whether <paramref name="directory"/> can be created and a file written in it (a read-only mount cannot).</summary>
        private static bool Usable(string directory, Action<string> report)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, $".openrt-write-test-{Guid.NewGuid():N}");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                report($"[WARN] ERR_STORAGE_UNWRITABLE: {directory}: {ex.Message}");
                return false;
            }
        }
    }
}
