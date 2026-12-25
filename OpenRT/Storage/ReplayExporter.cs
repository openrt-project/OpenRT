using System;
using System.IO;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Storage
{
    /// <summary>Outcome of exporting an <c>.ortr</c> replay package into <c>Exports/</c>.</summary>
    public sealed record ReplayExportResult(
        bool Succeeded,
        string? ExportedPath,
        string? ErrorCode,
        string? ErrorMessage);

    /// <summary>
    /// Atomically exports saved <c>.ortr</c> replay packages from <c>Replays/</c> into <c>Exports/</c>
    /// without clobbering existing files or permitting path traversal outside <c>Replays/</c>.
    /// </summary>
    public static class ReplayExporter
    {
        public const string ExportsFolderName = "Exports";
        public const string ErrReplayNotFound = "ERR_REPLAY_NOT_FOUND";
        public const string ErrReplayExportFailed = "ERR_REPLAY_EXPORT_FAILED";

        private const int MaxCollisionAttempts = 10_000;
        private static readonly object ExportMoveLock = new();
        private static readonly StringComparison PathComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        /// <summary>Where exported <c>.ortr</c> and <c>.rts</c> archives are written under <paramref name="dataRoot"/>.</summary>
        public static string ExportsDirectory(string dataRoot) => Path.Combine(dataRoot, ExportsFolderName);

        private static bool HasUnsafeRawPath(string rawPath)
        {
            // Reject control chars, non-exact .ortr endings, and segment trailing spaces/dots before Path.GetFullPath
            // because Win32 GetFullPathNameW silently strips trailing spaces and dots from path components.
            for (int i = 0; i < rawPath.Length; i++)
            {
                if (char.IsControl(rawPath[i]))
                    return true;
            }

            if (!rawPath.EndsWith(OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase))
                return true;

            int segmentStart = 0;
            for (int i = 0; i <= rawPath.Length; i++)
            {
                if (i < rawPath.Length && rawPath[i] != '/' && rawPath[i] != '\\')
                    continue;

                int segmentLen = i - segmentStart;
                if (segmentLen > 0)
                {
                    ReadOnlySpan<char> segment = rawPath.AsSpan(segmentStart, segmentLen);
                    char last = segment[^1];
                    if (char.IsWhiteSpace(last))
                        return true;
                    if (last == '.' && !segment.SequenceEqual(".") && !segment.SequenceEqual(".."))
                        return true;
                }

                segmentStart = i + 1;
            }

            return false;
        }

        private static bool TryResolveSourcePath(
            string fullDataRoot,
            string? replayRelativeOrFullPath,
            out string sourceFullPath,
            out string? errorMessage)
        {
            sourceFullPath = "";
            if (string.IsNullOrWhiteSpace(replayRelativeOrFullPath) || HasUnsafeRawPath(replayRelativeOrFullPath))
            {
                errorMessage = $"{ErrReplayNotFound}: replay path is missing or invalid.";
                return false;
            }

            string replaysRoot = Path.GetFullPath(ChartLibrary.ReplaysDirectory(fullDataRoot));
            string replaysPrefix = Path.EndsInDirectorySeparator(replaysRoot)
                ? replaysRoot
                : replaysRoot + Path.DirectorySeparatorChar;

            string osInput = replayRelativeOrFullPath
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);

            string candidate;
            try
            {
                candidate = Path.IsPathRooted(osInput)
                    ? Path.GetFullPath(osInput)
                    : Path.GetFullPath(Path.Combine(fullDataRoot, osInput));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                errorMessage = $"{ErrReplayNotFound}: {ex.Message}";
                return false;
            }

            // Confine exports strictly to .ortr packages inside <dataRoot>/Replays/ so arbitrary files cannot be copied out.
            if (!candidate.StartsWith(replaysPrefix, PathComparison)
                || !candidate.EndsWith(OrtrPackage.Extension, StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = $"{ErrReplayNotFound}: replay path is outside Replays/ or not an .ortr package.";
                return false;
            }

            if (!File.Exists(candidate))
            {
                errorMessage = $"{ErrReplayNotFound}: replay file does not exist.";
                return false;
            }

            try
            {
                string realReplaysRoot = ResolveRealPath(replaysRoot);
                string realReplaysPrefix = Path.EndsInDirectorySeparator(realReplaysRoot)
                    ? realReplaysRoot
                    : realReplaysRoot + Path.DirectorySeparatorChar;
                string realCandidate = ResolveRealPath(candidate);
                if (!realCandidate.StartsWith(realReplaysPrefix, PathComparison))
                {
                    errorMessage = $"{ErrReplayNotFound}: symlink target leaves Replays/.";
                    return false;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                errorMessage = $"{ErrReplayNotFound}: {ex.Message}";
                return false;
            }

            sourceFullPath = candidate;
            errorMessage = null;
            return true;
        }

        private static string ResolveRealPath(string fullPath, int depth = 0)
        {
            const int maxLinkHops = 40;
            if (depth > maxLinkHops)
                throw new IOException("Too many symbolic link levels.");
            string root = Path.GetPathRoot(fullPath) ?? Path.DirectorySeparatorChar.ToString();
            string relative = Path.GetRelativePath(root, fullPath);
            if (relative == ".")
                return Path.GetFullPath(root);

            string current = root;
            int hops = depth;
            foreach (string part in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                FileSystemInfo info = Directory.Exists(current)
                    ? new DirectoryInfo(current)
                    : new FileInfo(current);
                if (info.ResolveLinkTarget(returnFinalTarget: true) is FileSystemInfo target)
                {
                    if (++hops > maxLinkHops)
                        throw new IOException("Too many symbolic link levels.");
                    current = ResolveRealPath(Path.GetFullPath(target.FullName), hops);
                }
            }
            return Path.GetFullPath(current);
        }

        /// <summary>
        /// Copies an <c>.ortr</c> package from <c>Replays/</c> into <c>Exports/</c> via a flushed <c>.part</c> file
        /// and atomic rename, appending <c>-2</c>, <c>-3</c>, ... when the destination name is already occupied.
        /// A replay that holds what was typed in the free typing box is exported without it, and the file in
        /// <c>Replays/</c> stays as it is. <paramref name="chart"/>, the chart that was played, is needed for a replay in
        /// which the box was opened: without it, or with another chart, nothing is exported
        /// (<see cref="ErrReplayExportFailed"/>), as for a file that cannot be read as a replay.
        /// </summary>
        public static ReplayExportResult ExportOrtr(string dataRoot, string replayRelativeOrFullPath, BeatmapDifficulty? chart = null) =>
            ExportOrtr(dataRoot, replayRelativeOrFullPath, FileReplacement.Move, chart);

        /// <summary>The export with its move into <c>Exports/</c> given, for tests.</summary>
        public static ReplayExportResult ExportOrtr(
            string dataRoot, string replayRelativeOrFullPath, Action<string, string, bool> move, BeatmapDifficulty? chart = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);

            string fullDataRoot = Path.GetFullPath(dataRoot);
            if (!TryResolveSourcePath(fullDataRoot, replayRelativeOrFullPath, out string sourceFullPath, out string? notFoundMessage))
                return new ReplayExportResult(false, null, ErrReplayNotFound, notFoundMessage);

            string exportsDir = Path.GetFullPath(ExportsDirectory(fullDataRoot));
            string stem = Path.GetFileNameWithoutExtension(sourceFullPath);
            if (string.IsNullOrWhiteSpace(stem))
                stem = ReplayPath.FallbackSlug;

            string tempPath = Path.Combine(exportsDir, $".{stem}-{Guid.NewGuid():N}.part");
            bool moved = false;
            try
            {
                Directory.CreateDirectory(exportsDir);
                using (var source = new FileStream(sourceFullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var temp = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    CopyForSharing(source, temp, chart);
                    // Flush copied bytes to storage before the atomic rename into the visible Exports/ path.
                    temp.Flush(flushToDisk: true);
                }

                lock (ExportMoveLock)
                {
                    for (int attempt = 0; attempt < MaxCollisionAttempts; attempt++)
                    {
                        string fileName = attempt == 0
                            ? $"{stem}{OrtrPackage.Extension}"
                            : $"{stem}-{attempt + 1}{OrtrPackage.Extension}";
                        string candidatePath = Path.Combine(exportsDir, fileName);
                        if (File.Exists(candidatePath))
                            continue;

                        try
                        {
                            move(tempPath, candidatePath, false);
                        }
                        catch (IOException) when (File.Exists(candidatePath))
                        {
                            continue;
                        }

                        moved = true;
                        return new ReplayExportResult(true, candidatePath, null, null);
                    }
                }

                string limitMsg = $"{ErrReplayExportFailed}: exceeded {MaxCollisionAttempts} collision suffixes under '{exportsDir}'.";
                Console.WriteLine($"[WARN] {limitMsg}");
                return new ReplayExportResult(false, null, ErrReplayExportFailed, limitMsg);
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when ((ex is FileNotFoundException || ex is DirectoryNotFoundException) && !File.Exists(sourceFullPath))
            {
                return new ReplayExportResult(false, null, ErrReplayNotFound, $"{ErrReplayNotFound}: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                string message = $"{ErrReplayExportFailed}: {ex.Message}";
                Console.WriteLine($"[WARN] {message}");
                return new ReplayExportResult(false, null, ErrReplayExportFailed, message);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is ArgumentException || ex is OverflowException)
            {
                string message = $"{ErrReplayExportFailed}: {ex.Message}";
                Console.WriteLine($"[WARN] {message}");
                return new ReplayExportResult(false, null, ErrReplayExportFailed, message);
            }
            finally
            {
                if (!moved)
                    TryDeleteQuietly(tempPath);
            }
        }

        // A replay saved by an earlier version can hold what was typed in the free typing box, and an exported copy is made
        // to be shared, so such a replay is written again without it. Any other is copied byte for byte.
        private static void CopyForSharing(Stream source, Stream destination, BeatmapDifficulty? chart)
        {
            OrtrReplay replay = OrtrPackage.Read(source).Replay;
            bool removed = FreeTypingRedaction.MayHoldText(replay) && FreeTypingRedaction.Remove(replay, SectionsFor(replay, chart));
            source.Position = 0;
            if (!removed)
            {
                source.CopyTo(destination);
                return;
            }

            // The package's other entries go into the copy unchanged.
            using var package = PackageArchive.Open(source, leaveOpen: true);
            OrtrPackage.Write(destination, replay, package);
        }

        // The sections of another chart would take out the wrong inputs, so the chart has to be the one the replay names.
        private static TickJudgeTypingSection[] SectionsFor(OrtrReplay replay, BeatmapDifficulty? chart)
        {
            BeatmapDifficulty? played = chart == null ? null : RtmParser.ReadDetached(chart);
            string? wanted = replay.ChartHashHex;
            if (played != null && wanted != null
                && (string.Equals(wanted, ChartHashResolver.Resolve(played.ParentSet, played), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(wanted, chart!.EarlierChartHash, StringComparison.OrdinalIgnoreCase)))
            {
                return PlayEvaluator.ConvertTypingSections(played);
            }
            throw new InvalidDataException("the chart of the replay is not at hand, so its free typing text cannot be left out.");
        }

        private static void TryDeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] {ErrReplayExportFailed}: cleanup failed for '{path}': {ex.Message}");
            }
        }
    }
}
