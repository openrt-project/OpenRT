using System;
using System.IO;
using OpenRT.Configuration;

namespace OpenRT.Snapshots
{
    /// <summary>Finds the source checkout a development build runs from, and the main checkout when that one is a linked git worktree.</summary>
    public static class SourceCheckout
    {
        private const int MaxParentLevels = 5;

        /// <summary>The nearest folder at or above <paramref name="programDirectory"/> (up to five levels) holding <c>OpenRT.slnx</c>; null for an installed build.</summary>
        public static string? FindRoot(string programDirectory)
        {
            var dir = new DirectoryInfo(Path.GetFullPath(programDirectory));
            for (int level = 0; level <= MaxParentLevels && dir != null; level++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, UserStorage.SolutionFile))) return dir.FullName;
            }
            return null;
        }

        /// <summary>
        /// The root of the main checkout that <paramref name="root"/> belongs to. A linked worktree has a <c>.git</c> file that
        /// names its git folder inside the main checkout's <c>.git</c>; anything else (a normal checkout, no git data) is its own main.
        /// </summary>
        public static string MainRoot(string root)
        {
            string dotGit = Path.Combine(root, ".git");
            if (!File.Exists(dotGit)) return root;

            try
            {
                string text = File.ReadAllText(dotGit).Trim();
                const string prefix = "gitdir:";
                if (!text.StartsWith(prefix, StringComparison.Ordinal)) return root;

                string gitDir = Path.GetFullPath(Path.Combine(root, text[prefix.Length..].Trim()));
                string commonFile = Path.Combine(gitDir, "commondir");
                if (!File.Exists(commonFile)) return root;

                string common = Path.GetFullPath(Path.Combine(gitDir, File.ReadAllText(commonFile).Trim()))
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string? main = Path.GetDirectoryName(common);
                return main != null && Path.GetFileName(common) == ".git" ? main : root;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return root;
            }
        }
    }
}
