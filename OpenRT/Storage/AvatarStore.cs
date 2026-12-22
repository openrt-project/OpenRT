using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using OpenRT.Graphics;

namespace OpenRT.Storage
{
    /// <summary>Metadata for a discovered or imported profile image inside <c>Avatars/</c>.</summary>
    public sealed record AvatarEntry(string FileName, string FullPath, long WriteTicks);

    /// <summary>
    /// Manages local player profile images under <c>&lt;dataRoot&gt;/Avatars/</c> (<c>.png</c>, <c>.jpg</c>, <c>.jpeg</c>, <c>.webp</c>),
    /// enforcing path-traversal and symbolic-link containment, magic-byte header validation, and atomic <c>.part</c> imports.
    /// </summary>
    public sealed class AvatarStore
    {
        public const string AvatarsFolderName = "Avatars";
        public const long MaxAvatarBytes = 16L * 1024 * 1024;
        public const int MaxFileNameStemLength = 64;
        public const string FallbackStem = "avatar";

        private const int HeaderProbeBytes = 12;
        private static readonly string[] AllowedExtensions = { ".png", ".jpg", ".jpeg", ".webp" };
        private static readonly HashSet<char> InvalidFileChars = BuildInvalidFileChars();
        private readonly object importLock = new();

        public static IReadOnlyList<string> SupportedExtensions => AllowedExtensions;

        public string DataRoot { get; }
        public string AvatarsDirectory { get; }

        public AvatarStore(string dataRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            DataRoot = Path.GetFullPath(dataRoot);
            AvatarsDirectory = Path.Combine(DataRoot, AvatarsFolderName);
        }

        public static string DirectoryIn(string dataRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            return Path.Combine(Path.GetFullPath(dataRoot), AvatarsFolderName);
        }

        public static bool IsSupportedExtension(string? extension)
        {
            if (string.IsNullOrEmpty(extension)) return false;
            for (int i = 0; i < AllowedExtensions.Length; i++)
            {
                if (string.Equals(extension, AllowedExtensions[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Normalizes a stored avatar selection to a bare supported filename, or <c>""</c> when blank or unsafe.
        /// </summary>
        public static string NormalizeSelectionFileName(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            string trimmed = value.Trim();
            if (trimmed.Length == 0 || trimmed.Length > 255 || trimmed[0] == '.')
                return "";

            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (char.IsControl(ch) || ch is '/' or '\\' or ':' || InvalidFileChars.Contains(ch))
                    return "";
            }

            string ext = Path.GetExtension(trimmed);
            string stem = Path.GetFileNameWithoutExtension(trimmed);
            if (!IsSupportedExtension(ext) || string.IsNullOrWhiteSpace(stem) || stem is "." or "..")
                return "";

            return trimmed;
        }

        /// <summary>Detects PNG, JPEG, or WebP from magic bytes and returns the canonical lowercase extension.</summary>
        public static bool TryDetectImageFormat(ReadOnlySpan<byte> header, out string canonicalExtension)
        {
            // GIF and BMP are known to the decoder but are not avatar formats, so they end in the empty extension like anything else.
            canonicalExtension = ImageDecoding.TryDetectFormat(header, out ImageFileFormat format)
                ? format switch
                {
                    ImageFileFormat.Png => ".png",
                    ImageFileFormat.Jpeg => ".jpg",
                    ImageFileFormat.Webp => ".webp",
                    _ => ""
                }
                : "";
            return canonicalExtension.Length > 0;
        }

        /// <summary>Creates <see cref="AvatarsDirectory"/> if absent, rejecting symbolic-link directory escapes.</summary>
        public string EnsureDirectory()
        {
            var dirInfo = new DirectoryInfo(AvatarsDirectory);
            if (dirInfo.Exists && IsReparsePoint(dirInfo))
                throw new IOException("ERR_AVATAR_SYMLINK_REJECTED: Avatars directory cannot be a symbolic link.");

            Directory.CreateDirectory(AvatarsDirectory);
            dirInfo.Refresh();
            if (IsReparsePoint(dirInfo))
                throw new IOException("ERR_AVATAR_SYMLINK_REJECTED: Avatars directory cannot be a symbolic link.");

            return AvatarsDirectory;
        }

        /// <summary>Returns all valid profile images in <see cref="AvatarsDirectory"/> sorted by filename.</summary>
        public IReadOnlyList<AvatarEntry> ListAvatars()
        {
            if (!TryGetSafeAvatarsDirectory(out string canonicalDirPrefix))
                return Array.Empty<AvatarEntry>();

            var entries = new List<AvatarEntry>();
            try
            {
                foreach (string filePath in Directory.EnumerateFiles(AvatarsDirectory))
                {
                    string fileName = Path.GetFileName(filePath);
                    if (NormalizeSelectionFileName(fileName).Length == 0)
                        continue;

                    if (TryResolveContainedEntry(filePath, canonicalDirPrefix, out var entry))
                        entries.Add(entry!);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<AvatarEntry>();
            }

            entries.Sort(static (a, b) =>
            {
                int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.FileName, b.FileName);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.FileName, b.FileName);
            });
            return entries;
        }

        /// <summary>
        /// Resolves <paramref name="fileName"/> to a contained file inside <see cref="AvatarsDirectory"/> and its write ticks,
        /// or <see langword="null"/> when blank, missing, outside <c>Avatars/</c>, or a symlink escape.
        /// </summary>
        public AvatarEntry? ResolveAvatar(string? fileName)
        {
            string normalized = NormalizeSelectionFileName(fileName);
            if (normalized.Length == 0 || !TryGetSafeAvatarsDirectory(out string canonicalDirPrefix))
                return null;

            string candidatePath = Path.GetFullPath(Path.Combine(AvatarsDirectory, normalized));
            return TryResolveContainedEntry(candidatePath, canonicalDirPrefix, out var entry) ? entry : null;
        }

        /// <summary>
        /// Validates <paramref name="sourcePath"/> (non-symlink, 1 B to 16 MB, PNG/JPEG/WebP header) and copies it
        /// atomically via a <c>.part</c> file into <see cref="AvatarsDirectory"/>.
        /// </summary>
        public AvatarEntry ImportAvatar(string sourcePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

            string fullSource = Path.GetFullPath(sourcePath);
            if (Directory.Exists(fullSource) || !File.Exists(fullSource))
                throw new FileNotFoundException("ERR_AVATAR_SOURCE_MISSING: avatar image file was not found.", sourcePath);

            var sourceInfo = new FileInfo(fullSource);
            if (IsReparsePoint(sourceInfo))
                throw new InvalidDataException("ERR_AVATAR_SYMLINK_REJECTED: symbolic links cannot be imported as avatars.");
            if (sourceInfo.Length <= 0 || sourceInfo.Length > MaxAvatarBytes)
                throw new InvalidDataException($"ERR_AVATAR_SIZE_INVALID: avatar image must be between 1 byte and {MaxAvatarBytes} bytes.");

            using var sourceStream = new FileStream(fullSource, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (sourceStream.Length <= 0 || sourceStream.Length > MaxAvatarBytes)
                throw new InvalidDataException($"ERR_AVATAR_SIZE_INVALID: avatar image must be between 1 byte and {MaxAvatarBytes} bytes.");

            Span<byte> header = stackalloc byte[HeaderProbeBytes];
            int headerRead = ReadUpTo(sourceStream, header);
            if (!TryDetectImageFormat(header[..headerRead], out string detectedExt))
                throw new InvalidDataException("ERR_AVATAR_FORMAT_INVALID: file is not a valid PNG, JPEG, or WebP image.");

            string sourceExt = Path.GetExtension(fullSource);
            string finalExt = detectedExt == ".jpg" && string.Equals(sourceExt, ".jpeg", StringComparison.OrdinalIgnoreCase)
                ? ".jpeg"
                : detectedExt;
            string sanitizedName = SanitizeStem(Path.GetFileNameWithoutExtension(fullSource)) + finalExt;

            EnsureDirectory();
            string targetPath = Path.GetFullPath(Path.Combine(AvatarsDirectory, sanitizedName));
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (string.Equals(fullSource, targetPath, pathComparison))
            {
                var selfInfo = new FileInfo(targetPath);
                return new AvatarEntry(selfInfo.Name, selfInfo.FullName, selfInfo.LastWriteTimeUtc.Ticks);
            }

            string tempPath = Path.Combine(AvatarsDirectory, $".{sanitizedName}.{Guid.NewGuid():N}.part");
            bool moved = false;
            try
            {
                sourceStream.Position = 0;
                using (var destStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    CopyBounded(sourceStream, destStream, MaxAvatarBytes);
                    destStream.Flush(flushToDisk: true);
                }

                lock (importLock)
                {
                    if (Directory.Exists(targetPath))
                        throw new IOException("ERR_AVATAR_DESTINATION_IS_DIRECTORY: destination avatar path is a directory.");

                    long previousTicks = 0L;
                    if (File.Exists(targetPath))
                    {
                        var existingInfo = new FileInfo(targetPath);
                        if (IsReparsePoint(existingInfo))
                            throw new IOException("ERR_AVATAR_SYMLINK_REJECTED: destination avatar file is a symbolic link.");
                        previousTicks = existingInfo.LastWriteTimeUtc.Ticks;
                    }

                    FileReplacement.Move(tempPath, targetPath, overwrite: true);
                    moved = true;

                    var finalInfo = new FileInfo(targetPath);
                    long writeTicks = finalInfo.LastWriteTimeUtc.Ticks;
                    if (previousTicks > 0 && writeTicks <= previousTicks)
                    {
                        long bumpedTicks = previousTicks + TimeSpan.TicksPerMillisecond;
                        SetLastWriteTimeUtcWithWindowsRetry(targetPath, new DateTime(bumpedTicks, DateTimeKind.Utc));
                        finalInfo.Refresh();
                        writeTicks = finalInfo.LastWriteTimeUtc.Ticks;
                    }

                    return new AvatarEntry(finalInfo.Name, finalInfo.FullName, writeTicks);
                }
            }
            finally
            {
                if (!moved) TryDeleteQuietly(tempPath);
            }
        }

        private bool TryGetSafeAvatarsDirectory(out string canonicalDirPrefix)
        {
            canonicalDirPrefix = "";
            if (!Directory.Exists(AvatarsDirectory))
                return false;

            var dirInfo = new DirectoryInfo(AvatarsDirectory);
            if (IsReparsePoint(dirInfo))
                return false;

            canonicalDirPrefix = WithTrailingSeparator(ResolveCanonicalDirectory(dirInfo));
            return true;
        }

        private bool TryResolveContainedEntry(string candidatePath, string canonicalDirPrefix, out AvatarEntry? entry)
        {
            entry = null;
            var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string lexicalPrefix = WithTrailingSeparator(AvatarsDirectory);
            string fullCandidate = Path.GetFullPath(candidatePath);
            if (!fullCandidate.StartsWith(lexicalPrefix, pathComparison))
                return false;

            // Coordinate header probes with ImportAvatar so open read handles cannot block Windows MoveFileExW replacements.
            lock (importLock)
            {
                if (!File.Exists(fullCandidate))
                    return false;

                try
                {
                    var info = new FileInfo(fullCandidate);
                    FileInfo targetFile = info;
                    if (IsReparsePoint(info))
                    {
                        var resolved = File.ResolveLinkTarget(fullCandidate, returnFinalTarget: true);
                        if (resolved is not FileInfo resolvedFile || !resolvedFile.Exists)
                            return false;
                        string resolvedFull = Path.GetFullPath(resolvedFile.FullName);
                        if (!resolvedFull.StartsWith(canonicalDirPrefix, pathComparison))
                            return false;
                        targetFile = resolvedFile;
                    }

                    if (targetFile.Length <= 0 || targetFile.Length > MaxAvatarBytes)
                        return false;

                    using (var probeStream = new FileStream(targetFile.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (probeStream.Length <= 0 || probeStream.Length > MaxAvatarBytes)
                            return false;

                        Span<byte> header = stackalloc byte[HeaderProbeBytes];
                        int headerRead = ReadUpTo(probeStream, header);
                        if (!TryDetectImageFormat(header[..headerRead], out _))
                            return false;
                    }

                    long writeTicks = Math.Max(info.LastWriteTimeUtc.Ticks, targetFile.LastWriteTimeUtc.Ticks);
                    entry = new AvatarEntry(info.Name, info.FullName, writeTicks);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            }
        }

        private static string ResolveCanonicalDirectory(DirectoryInfo dirInfo)
        {
            var stack = new Stack<string>();
            DirectoryInfo? current = dirInfo;
            while (current != null)
            {
                try
                {
                    if (IsReparsePoint(current) && Directory.ResolveLinkTarget(current.FullName, returnFinalTarget: true) is DirectoryInfo target)
                    {
                        string resolved = Path.GetFullPath(target.FullName);
                        while (stack.Count > 0) resolved = Path.Combine(resolved, stack.Pop());
                        return Path.GetFullPath(resolved);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    break;
                }

                if (current.Parent == null) break;
                stack.Push(current.Name);
                current = current.Parent;
            }
            return Path.GetFullPath(dirInfo.FullName);
        }

        private static string SanitizeStem(string? rawStem)
        {
            if (string.IsNullOrWhiteSpace(rawStem)) return FallbackStem;
            var sb = new StringBuilder(Math.Min(rawStem.Length, MaxFileNameStemLength));
            Span<char> runeChars = stackalloc char[2];
            bool prevSpace = false;
            foreach (Rune rune in rawStem.EnumerateRunes())
            {
                if (rune == Rune.ReplacementChar || Rune.IsControl(rune))
                    continue;
                if (rune.Utf16SequenceLength == 1)
                {
                    char ch = (char)rune.Value;
                    if (ch is '/' or '\\' or ':' || InvalidFileChars.Contains(ch))
                        continue;
                }
                if (Rune.IsWhiteSpace(rune))
                {
                    if (sb.Length > 0 && !prevSpace)
                    {
                        if (sb.Length + 1 > MaxFileNameStemLength) break;
                        sb.Append('_');
                        prevSpace = true;
                    }
                    continue;
                }
                if (sb.Length + rune.Utf16SequenceLength > MaxFileNameStemLength)
                    break;
                prevSpace = false;
                int written = rune.EncodeToUtf16(runeChars);
                sb.Append(runeChars[..written]);
            }

            string cleaned = sb.ToString().Trim('.', ' ', '_');
            return cleaned.Length == 0 || cleaned is "." or ".." ? FallbackStem : cleaned;
        }

        private static void CopyBounded(Stream source, Stream destination, long maxBytes)
        {
            byte[] buffer = new byte[64 * 1024];
            long total = 0L;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    throw new InvalidDataException($"ERR_AVATAR_SIZE_INVALID: avatar image exceeds {maxBytes} bytes.");
                destination.Write(buffer, 0, read);
            }
            if (total <= 0)
                throw new InvalidDataException("ERR_AVATAR_SIZE_INVALID: avatar image cannot be empty.");
        }

        private static int ReadUpTo(Stream stream, Span<byte> buffer)
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int n = stream.Read(buffer[total..]);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static bool IsReparsePoint(FileSystemInfo info) =>
            (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget != null;

        private static string WithTrailingSeparator(string path) =>
            path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

        private static HashSet<char> BuildInvalidFileChars()
        {
            var set = new HashSet<char>(Path.GetInvalidFileNameChars());
            set.Add('/');
            set.Add('\\');
            set.Add(':');
            return set;
        }

        private static void SetLastWriteTimeUtcWithWindowsRetry(string targetPath, DateTime utcTime)
        {
            int maxAttempts = OperatingSystem.IsWindows() ? 8 : 1;
            int delayMs = 2;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.SetLastWriteTimeUtc(targetPath, utcTime);
                    return;
                }
                catch (Exception ex) when (attempt < maxAttempts && (ex is IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(delayMs);
                    delayMs = Math.Min(delayMs * 2, 20);
                }
            }
        }

        private static void TryDeleteQuietly(string path)
        {
            int maxAttempts = OperatingSystem.IsWindows() ? 6 : 1;
            int delayMs = 2;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt == maxAttempts) return;
                    Thread.Sleep(delayMs);
                    delayMs = Math.Min(delayMs * 2, 20);
                }
            }
        }
    }
}
