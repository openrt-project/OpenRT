using System;
using System.Globalization;
using System.IO;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storage
{
    /// <summary>Metadata returned after atomically writing a replay package under <c>Replays/</c>.</summary>
    public sealed record ReplayWriteResult(
        string RelativePath,
        string FullPath,
        string ReplaySha256,
        long FileLength,
        long WriteTicks);

    /// <summary>
    /// Computes canonical <c>Replays/YYYY-MM/&lt;utc&gt;-&lt;slug&gt;-&lt;sha8&gt;.ortr</c> paths and writes
    /// <c>.ortr</c> packages atomically without overwriting hash-prefix collisions.
    /// </summary>
    public static class ReplayPath
    {
        public const string ReplaysFolderName = "Replays";
        public const int MaxSlugLength = 48;
        public const string FallbackSlug = "chart";
        public const int ShaPrefixLength = 8;

        private const int MaxCollisionAttempts = 10_000;
        private static readonly long MaxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
        private static readonly object WriteMoveLock = new();

        /// <summary>
        /// Converts <paramref name="chartTitle"/> to an ASCII lowercase <c>a-z0-9-</c> slug capped at
        /// <see cref="MaxSlugLength"/> characters, falling back to <see cref="FallbackSlug"/>.
        /// </summary>
        public static string BuildSlug(string? chartTitle)
        {
            if (string.IsNullOrWhiteSpace(chartTitle))
                return FallbackSlug;

            var sb = new StringBuilder(Math.Min(chartTitle.Length, MaxSlugLength));
            bool lastDash = false;
            foreach (char ch in chartTitle)
            {
                if (sb.Length >= MaxSlugLength) break;
                if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
                {
                    sb.Append(ch);
                    lastDash = false;
                }
                else if (ch is >= 'A' and <= 'Z')
                {
                    sb.Append((char)(ch - 'A' + 'a'));
                    lastDash = false;
                }
                else if (!lastDash && sb.Length > 0)
                {
                    sb.Append('-');
                    lastDash = true;
                }
            }

            while (sb.Length > 0 && sb[^1] == '-')
                sb.Length--;

            return sb.Length == 0 ? FallbackSlug : sb.ToString();
        }

        /// <summary>Resolves <paramref name="playedAtUnixSeconds"/> to UTC, falling back when absent or out of range.</summary>
        public static DateTimeOffset ResolveTimestampUtc(ulong? playedAtUnixSeconds, DateTimeOffset? fallbackUtc = null)
        {
            if (playedAtUnixSeconds is ulong unix && unix <= (ulong)MaxUnixSeconds)
                return DateTimeOffset.FromUnixTimeSeconds((long)unix);
            return (fallbackUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        }

        /// <summary>
        /// Builds the forward-slash-normalized relative path
        /// <c>Replays/YYYY-MM/&lt;utc&gt;-&lt;slug&gt;-&lt;sha8&gt;[-N].ortr</c>.
        /// </summary>
        public static string BuildRelativePath(
            DateTimeOffset playedAtUtc,
            string? chartTitle,
            string replaySha256,
            int collisionSuffix = 0)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(replaySha256);
            if (replaySha256.Length < ShaPrefixLength)
            {
                throw new ArgumentException(
                    $"ERR_REPLAY_PATH_HASH_INVALID: replaySha256 must contain at least {ShaPrefixLength} hex characters.",
                    nameof(replaySha256));
            }
            if (collisionSuffix < 0 || collisionSuffix == 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(collisionSuffix),
                    collisionSuffix,
                    "ERR_REPLAY_PATH_SUFFIX_INVALID: collisionSuffix must be 0 or >= 2.");
            }

            DateTimeOffset utc = playedAtUtc.ToUniversalTime();
            string monthFolder = utc.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            string stamp = utc.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
            string slug = BuildSlug(chartTitle);
            string sha8 = replaySha256[..ShaPrefixLength].ToLowerInvariant();
            string suffix = collisionSuffix >= 2 ? $"-{collisionSuffix}" : "";

            return $"{ReplaysFolderName}/{monthFolder}/{stamp}-{slug}-{sha8}{suffix}{OrtrPackage.Extension}";
        }

        /// <summary>Returns <paramref name="fullPath"/> relative to <paramref name="dataRoot"/> using forward slashes.</summary>
        public static string NormalizeRelativePath(string dataRoot, string fullPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);

            string normalizedRoot = Path.GetFullPath(dataRoot);
            string normalizedFull = Path.GetFullPath(fullPath);
            string relative = Path.GetRelativePath(normalizedRoot, normalizedFull).Replace('\\', '/');
            if (relative.StartsWith("./", StringComparison.Ordinal))
                relative = relative[2..];
            return relative;
        }

        /// <summary>Resolves a forward-slash-normalized relative replay path under <paramref name="dataRoot"/>.</summary>
        public static string ResolveFullPath(string dataRoot, string relativePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

            string osRelative = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(Path.GetFullPath(dataRoot), osRelative));
        }

        /// <summary>
        /// Writes <paramref name="replay"/> atomically under <c>Replays/YYYY-MM/</c> via <see cref="OrtrPackage.Write(Stream, OrtrReplay, PackageArchive?)"/>,
        /// appending <c>-2</c>, <c>-3</c>, ... when a file already occupies the target name.
        /// </summary>
        public static ReplayWriteResult WriteAtomic(
            string dataRoot,
            OrtrReplay replay,
            string? chartTitle = null,
            DateTimeOffset? fallbackUtc = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(replay);

            string fullDataRoot = Path.GetFullPath(dataRoot);
            byte[] replayCbor = OrtrPackage.EncodeReplayCbor(replay);
            string replaySha256 = OrtrPackage.ComputeReplaySha256(replayCbor);
            DateTimeOffset playedAtUtc = ResolveTimestampUtc(replay.PlayedAtUnixSeconds, fallbackUtc);

            string monthDir = Path.Combine(
                ChartLibrary.ReplaysDirectory(fullDataRoot),
                playedAtUtc.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(monthDir);

            string tempPath = Path.Combine(monthDir, $".write-{Guid.NewGuid():N}.tmp");
            bool moved = false;
            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    OrtrPackage.Write(stream, replay);
                    // Flush archive bytes to storage before the atomic rename into the final .ortr path.
                    stream.Flush(flushToDisk: true);
                }

                lock (WriteMoveLock)
                {
                    for (int attempt = 0; attempt < MaxCollisionAttempts; attempt++)
                    {
                        int suffix = attempt == 0 ? 0 : attempt + 1;
                        string relativePath = BuildRelativePath(playedAtUtc, chartTitle, replaySha256, suffix);
                        string candidateFullPath = ResolveFullPath(fullDataRoot, relativePath);
                        if (File.Exists(candidateFullPath))
                            continue;

                        try
                        {
                            FileReplacement.Move(tempPath, candidateFullPath, overwrite: false);
                        }
                        catch (IOException) when (File.Exists(candidateFullPath))
                        {
                            continue;
                        }

                        moved = true;
                        var info = new FileInfo(candidateFullPath);
                        return new ReplayWriteResult(
                            relativePath,
                            candidateFullPath,
                            replaySha256,
                            info.Length,
                            info.LastWriteTimeUtc.Ticks);
                    }
                }

                throw new IOException($"ERR_REPLAY_PATH_COLLISION_LIMIT: exceeded {MaxCollisionAttempts} collision suffixes under '{monthDir}'.");
            }
            finally
            {
                if (!moved)
                    TryDeleteQuietly(tempPath);
            }
        }

        /// <summary>
        /// Where <see cref="WriteAtomic"/> would put <paramref name="replay"/>, for a play whose file cannot be written: its row
        /// then names the place a later write gives the file. Length and time are those of no file.
        /// </summary>
        public static ReplayWriteResult Unwritten(string dataRoot, OrtrReplay replay, string? chartTitle = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(replay);
            string replaySha256 = OrtrPackage.ComputeReplaySha256(OrtrPackage.EncodeReplayCbor(replay));
            string relativePath = BuildRelativePath(ResolveTimestampUtc(replay.PlayedAtUnixSeconds), chartTitle, replaySha256);
            return new ReplayWriteResult(relativePath, ResolveFullPath(dataRoot, relativePath), replaySha256, FileLength: 0L, WriteTicks: 0L);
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
                Console.WriteLine($"[WARN] ERR_REPLAY_PATH_CLEANUP_FAILED: {path}: {ex.Message}");
            }
        }
    }
}
