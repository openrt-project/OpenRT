using System;
using System.IO;
using OpenRT.Configuration;

namespace OpenRT.Snapshots
{
    /// <summary>
    /// The data folder of a visual snapshot or performance run when <c>OPENRT_DATA_DIR</c> names none: a new empty folder in the
    /// system's temporary folder, so a run never reads or changes the player's settings, caches or logs. Its <c>Beatmaps</c>
    /// folder is a link to the chart library the player's own data folder would use, so the run sees the same charts.
    /// </summary>
    public static class SnapshotDataFolder
    {
        /// <summary>
        /// The data folder for a snapshot or performance run, given the folder the program resolved for itself. A usable
        /// <c>OPENRT_DATA_DIR</c> (<see cref="StorageKind.Override"/>) is accepted. Any other kind, which includes a relative or
        /// unwritable value that made the resolution fall back to the player's own folder, is replaced by a fresh folder
        /// (<see cref="CreateFresh"/>), so the run can never read or change a player's settings, caches or logs.
        /// </summary>
        public static StorageLocation ForRun(StorageLocation resolved, string programDirectory, Action<string> report) =>
            resolved.Kind == StorageKind.Override ? resolved : CreateFresh(resolved, programDirectory, report);

        /// <summary>
        /// Makes the folder and links the library of <paramref name="normal"/>, the data folder the program resolved for itself
        /// (<see cref="UserStorage.Resolve(string, Action{string})"/>); nothing in it is read. When that folder has no
        /// <c>Beatmaps</c> folder (a linked worktree keeps none) the main checkout's is used. A library that cannot be found or
        /// linked is reported and the run goes on with an empty one. A symbolic link needs a privilege on Windows (Developer Mode).
        /// </summary>
        public static StorageLocation CreateFresh(StorageLocation normal, string programDirectory, Action<string> report)
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-snapshot-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            string? library = FindLibrary(normal.Root, programDirectory);
            if (library == null)
            {
                report($"[WARN] ERR_SNAPSHOT_NO_LIBRARY: no {ChartFolderName} folder in {normal.Root} or the main checkout; the run has no charts");
            }
            else
            {
                try
                {
                    Directory.CreateSymbolicLink(Path.Combine(root, ChartFolderName), library);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    report($"[WARN] ERR_SNAPSHOT_LIBRARY_LINK_FAILED: {library}: {ex.Message}; the run has no charts");
                }
            }
            return new StorageLocation(root, StorageKind.Snapshot);
        }

        private const string ChartFolderName = "Beatmaps";

        /// <summary>The first existing <c>Beatmaps</c> folder of the player's data folder and then the main checkout; null when neither exists.</summary>
        public static string? FindLibrary(string normalDataRoot, string programDirectory)
        {
            string own = Path.Combine(normalDataRoot, ChartFolderName);
            if (Directory.Exists(own)) return own;

            string? checkout = SourceCheckout.FindRoot(programDirectory);
            if (checkout == null) return null;
            string main = Path.Combine(SourceCheckout.MainRoot(checkout), ChartFolderName);
            return Directory.Exists(main) ? main : null;
        }

        /// <summary>
        /// Deletes a folder made by <see cref="CreateFresh"/>. The library link is removed as a link, so the charts it points at
        /// stay. Returns false, with nothing thrown, when something in it could not be deleted.
        /// </summary>
        public static bool TryDelete(StorageLocation location)
        {
            if (location.Kind != StorageKind.Snapshot) return false;
            try
            {
                string link = Path.Combine(location.Root, ChartFolderName);
                if (Directory.Exists(link) && new DirectoryInfo(link).LinkTarget != null) Directory.Delete(link);
                Directory.Delete(location.Root, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
