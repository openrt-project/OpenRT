using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenRT.Snapshots
{
    /// <summary>A snapshot command that cannot continue; <see cref="Code"/> is the <c>ERR_SNAPSHOT_*</c> code the log line carries.</summary>
    public sealed class SnapshotException : Exception
    {
        public string Code { get; }

        public SnapshotException(string code, string message) : base($"{code}: {message}")
        {
            Code = code;
        }
    }

    /// <summary>
    /// The folders of approved baseline runs, <c>.local/snapshots/&lt;label&gt;/</c> at the root of the main checkout, one store shared
    /// by every worktree. The shots hold art from the player's chart library, so the store is outside version control.
    /// </summary>
    public static class SnapshotStore
    {
        public const string StoreVariable = "OPENRT_SNAPSHOT_STORE";
        private static readonly Regex Label = new(@"^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// The store folder: <c>OPENRT_SNAPSHOT_STORE</c> when it is an absolute path, otherwise <c>.local/snapshots</c> in the main
        /// checkout of the source tree the program was built in. Throws <c>ERR_SNAPSHOT_STORE_UNAVAILABLE</c> for an installed build
        /// without the variable.
        /// </summary>
        public static string Root(string programDirectory, Func<string, string?> environment)
        {
            string? requested = environment(StoreVariable);
            if (!string.IsNullOrWhiteSpace(requested))
            {
                if (!Path.IsPathRooted(requested))
                    throw new SnapshotException("ERR_SNAPSHOT_STORE_UNAVAILABLE", $"{StoreVariable} must be an absolute path, got '{requested}'");
                return Path.GetFullPath(requested);
            }

            string? checkout = SourceCheckout.FindRoot(programDirectory);
            if (checkout == null)
                throw new SnapshotException("ERR_SNAPSHOT_STORE_UNAVAILABLE", $"no source checkout above {programDirectory}; set {StoreVariable} to a folder");
            return Path.Combine(SourceCheckout.MainRoot(checkout), ".local", "snapshots");
        }

        /// <summary>
        /// The folder a baseline argument names: a bare label is a folder of the store, anything with a path separator is a folder
        /// path. <paramref name="storeRoot"/> is called only for a label. Throws <c>ERR_SNAPSHOT_BASELINE_MISSING</c> when the folder
        /// holds no shots.
        /// </summary>
        public static string ResolveBaseline(string labelOrPath, Func<string> storeRoot)
        {
            bool isPath = labelOrPath.Contains(Path.DirectorySeparatorChar) || labelOrPath.Contains(Path.AltDirectorySeparatorChar);
            string folder = isPath ? Path.GetFullPath(labelOrPath) : Path.Combine(storeRoot(), CheckLabel(labelOrPath));
            if (!Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*.png").Any())
                throw new SnapshotException("ERR_SNAPSHOT_BASELINE_MISSING", $"no baseline shots in {folder}");
            return folder;
        }

        /// <summary>
        /// Copies the shots of <paramref name="runFolder"/> into the store folder for <paramref name="label"/> and returns that folder.
        /// A shot already there under the same name (whatever its number) is replaced and the others stay, so approving a filtered run
        /// updates only its shots; <paramref name="replace"/> empties the baseline first. Diff images are not copied.
        /// </summary>
        public static string Approve(string runFolder, string label, bool replace, string storeRoot)
        {
            CheckLabel(label);
            if (!Directory.Exists(runFolder))
                throw new SnapshotException("ERR_SNAPSHOT_RUN_MISSING", $"{runFolder} is not a folder");
            var shots = SnapshotComparer.IndexShots(runFolder);
            if (shots.Count == 0)
                throw new SnapshotException("ERR_SNAPSHOT_RUN_MISSING", $"no shots in {runFolder}");

            string destination = Path.Combine(storeRoot, label);
            // Approving a baseline into itself would delete the shots about to be copied.
            if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(runFolder)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new SnapshotException("ERR_SNAPSHOT_APPROVE_SAME_FOLDER", $"{runFolder} is the baseline '{label}' itself");
            Directory.CreateDirectory(destination);
            foreach (string existing in Directory.EnumerateFiles(destination, "*.png").ToList())
            {
                if (replace || shots.ContainsKey(SnapshotComparer.ShotName(existing))) File.Delete(existing);
            }
            foreach (string file in shots.Values)
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
            return destination;
        }

        private static string CheckLabel(string label)
        {
            if (!Label.IsMatch(label))
                throw new SnapshotException("ERR_SNAPSHOT_LABEL_INVALID", $"'{label}' is not a baseline label: use letters, digits, '.', '_' and '-'");
            return label;
        }
    }
}
