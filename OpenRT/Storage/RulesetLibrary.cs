using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Storage
{
    /// <summary>One built-in or user-authored custom ruleset managed by <see cref="RulesetLibrary"/>.</summary>
    public sealed record RulesetEntry(
        string Id,
        bool IsBuiltIn,
        string? FilePath,
        string FunctionalHash,
        CustomRulesetDefinition Definition);

    /// <summary>Outcome of importing an external <c>.ruleset</c> JSON file into <see cref="RulesetLibrary"/>.</summary>
    public sealed record RulesetImportResult(
        bool Success,
        RulesetEntry? Entry,
        string? ErrorCode,
        string? ErrorMessage);

    /// <summary>
    /// Manages immutable built-in ruleset templates alongside user-authored <c>.ruleset</c> JSON files
    /// under <c>&lt;dataRoot&gt;/Rulesets/</c>, enforcing validation, symlink/traversal containment,
    /// built-in immutability, size caps, and atomic writes.
    /// </summary>
    public sealed class RulesetLibrary
    {
        public const string RulesetsFolderName = "Rulesets";
        public const string FileExtension = ".ruleset";
        public const string PinnedFileName = "pinned.json";
        public const string BuiltInIdPrefix = "builtin:";
        public const long MaxRulesetBytes = 1024L * 1024L;
        public const long MaxPinnedBytes = 64L * 1024L;
        public const int MaxFileNameStemLength = 64;
        public const string FallbackStem = "custom-ruleset";

        /// <summary>
        /// Rhythm Typer's judge-level scoring. It scores finished plays again and can be cloned; no play is judged by it.
        /// </summary>
        public const string IdTypingStandardJ4 = "builtin:typing-standard-j4";

        /// <summary>The typing mode's Rhythm Judge rules; the level chosen is a setting of its own.</summary>
        public const string IdTypingRhythmJudge = "builtin:typing-rhythm-judge";

        /// <summary>The lane modes' Rhythm Judge row. It stands for every level; a saved choice names its level.</summary>
        public const string IdVsrgRhythmJudge = "builtin:vsrg-rhythm-judge-r7";
        public const string IdVsrgContinuousJ4 = "builtin:vsrg-continuous-j4";
        public const string IdVsrgContinuousJ5 = "builtin:vsrg-continuous-j5";
        public const string IdVsrgContinuousJ6 = "builtin:vsrg-continuous-j6";
        public const string IdVsrgContinuousJ7 = "builtin:vsrg-continuous-j7";
        public const string IdVsrgContinuousJ8 = "builtin:vsrg-continuous-j8";
        public const string IdVsrgContinuousJ9 = "builtin:vsrg-continuous-j9";
        public const string IdVsrgTimedOd8 = "builtin:vsrg-timed-od8";
        public const string IdVsrgTimedOd9 = "builtin:vsrg-timed-od9";
        public const string IdVsrgTimedOd10 = "builtin:vsrg-timed-od10";

        /// <summary>osu!mania rules at each chart's own OD: a saved choice, not a listed ruleset.</summary>
        public const string IdVsrgTimedChartOd = "builtin:vsrg-timed-chart-od";

        private static readonly HashSet<char> InvalidFileChars = BuildInvalidFileChars();
        private static readonly (string Id, CustomRulesetDefinition Definition, string FunctionalHash)[] BuiltIns = BuildBuiltIns();
        private static readonly Dictionary<string, int> BuiltInIndex = BuildBuiltInIndex();

        private readonly object ioLock = new();
        private HashSet<string>? pinnedCache;

        public string DataRoot { get; }
        public string RulesetsDirectory { get; }
        public string PinnedFilePath => Path.Combine(RulesetsDirectory, PinnedFileName);

        /// <summary>The step that replaces <c>pinned.json</c>, given by tests that let it fail.</summary>
        internal Action<string, string, bool> MovePinned { get; init; } = FileReplacement.Move;

        public RulesetLibrary(string dataRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            DataRoot = Path.GetFullPath(dataRoot);
            RulesetsDirectory = Path.Combine(DataRoot, RulesetsFolderName);
        }

        /// <summary>
        /// The id a built-in ruleset has for the saved <paramref name="id"/>: an id of Rhythm Judge under its former name,
        /// Pulse, becomes today's, and every other id is returned as it is.
        /// </summary>
        public static string CurrentRulesetId(string id)
        {
            string saved = id.Trim();
            if (saved.Equals("builtin:typing-pulse", StringComparison.OrdinalIgnoreCase)) return RulesetLibrary.IdTypingRhythmJudge;

            const string formerLanePrefix = "builtin:vsrg-pulse-p";
            return saved.StartsWith(formerLanePrefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(saved.AsSpan(formerLanePrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int level)
                && RhythmJudgeRules.IsValidLevel(level)
                    ? VsrgRulesetChoice.IdOfRhythmJudge(level)
                    : id;
        }

        /// <summary>Whether <paramref name="id"/> names rules this build has, listed or saved only.</summary>
        public static bool HasBuiltIn(string id) => BuiltInIndex.ContainsKey(id.Trim()) || VsrgRulesetChoice.Names(id);

        /// <summary>Whether <paramref name="id"/> names Rhythm Judge, which no ruleset of the player's own can express.</summary>
        public static bool IsRhythmJudgeId(string? id) =>
            id != null && (id.Equals(IdTypingRhythmJudge, StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("builtin:vsrg-rhythm-judge-", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Whether a play can be judged by <paramref name="id"/>: the built-in rules can, except Rhythm Typer's judge-level
        /// scoring, which Rhythm Judge replaces for plays.
        /// </summary>
        public static bool JudgesPlays(string? id) =>
            id != null && id.StartsWith(BuiltInIdPrefix, StringComparison.OrdinalIgnoreCase)
            && !id.Equals(IdTypingStandardJ4, StringComparison.OrdinalIgnoreCase);

        /// <summary>Snapshot of all pinned ruleset identifiers persisted in <c>pinned.json</c>.</summary>
        public IReadOnlySet<string> PinnedIds
        {
            get
            {
                lock (ioLock)
                {
                    return new HashSet<string>(EnsurePinnedLoadedUnlocked(), StringComparer.OrdinalIgnoreCase);
                }
            }
        }

        /// <summary>Returns whether <paramref name="id"/> is currently pinned.</summary>
        public bool IsPinned(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (ioLock)
                return EnsurePinnedLoadedUnlocked().Contains(id.Trim());
        }

        /// <summary>Toggles the pinned state of <paramref name="id"/> and persists <c>pinned.json</c>; returns the new pinned state.</summary>
        public bool TogglePinned(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("ERR_RULESET_INVALID_ID: ruleset id cannot be empty.", nameof(id));

            string trimmed = id.Trim();
            lock (ioLock)
            {
                var next = new HashSet<string>(EnsurePinnedLoadedUnlocked(), StringComparer.OrdinalIgnoreCase);
                bool nowPinned = !next.Remove(trimmed);
                if (nowPinned) next.Add(trimmed);
                WritePinnedAtomicallyUnlocked(next);
                pinnedCache = next;
                return nowPinned;
            }
        }

        /// <summary>Sets the pinned state of <paramref name="id"/> and persists <c>pinned.json</c> when changed.</summary>
        public bool SetPinned(string id, bool pinned)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("ERR_RULESET_INVALID_ID: ruleset id cannot be empty.", nameof(id));

            string trimmed = id.Trim();
            lock (ioLock)
            {
                var next = new HashSet<string>(EnsurePinnedLoadedUnlocked(), StringComparer.OrdinalIgnoreCase);
                bool changed = pinned ? next.Add(trimmed) : next.Remove(trimmed);
                if (changed)
                {
                    WritePinnedAtomicallyUnlocked(next);
                    pinnedCache = next;
                }
                return changed;
            }
        }

        /// <summary>Creates <see cref="RulesetsDirectory"/> if absent, rejecting symbolic-link directory escapes.</summary>
        public string EnsureDirectory()
        {
            var dirInfo = new DirectoryInfo(RulesetsDirectory);
            if (dirInfo.Exists && IsReparsePoint(dirInfo))
                throw new IOException("ERR_RULESET_SYMLINK_REJECTED: Rulesets directory cannot be a symbolic link.");

            Directory.CreateDirectory(RulesetsDirectory);
            dirInfo.Refresh();
            if (IsReparsePoint(dirInfo))
                throw new IOException("ERR_RULESET_SYMLINK_REJECTED: Rulesets directory cannot be a symbolic link.");

            return RulesetsDirectory;
        }

        /// <summary>Returns all built-in presets followed by all valid user <c>.ruleset</c> entries.</summary>
        public IReadOnlyList<RulesetEntry> ListAll()
        {
            var results = new List<RulesetEntry>(BuiltIns.Length);
            for (int i = 0; i < BuiltIns.Length; i++)
            {
                var b = BuiltIns[i];
                results.Add(new RulesetEntry(b.Id, IsBuiltIn: true, FilePath: null, b.FunctionalHash, b.Definition.Clone()));
            }

            if (!TryGetSafeRulesetsDirectory(out string canonicalDirPrefix))
                return results;

            var custom = new List<RulesetEntry>();
            try
            {
                foreach (string file in Directory.EnumerateFiles(RulesetsDirectory, "*" + FileExtension, SearchOption.TopDirectoryOnly))
                {
                    if (TryLoadContainedEntry(file, canonicalDirPrefix, out var entry) && entry is not null)
                        custom.Add(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return results;
            }

            custom.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            results.AddRange(custom);
            return results;
        }

        /// <summary>Looks up a built-in or user custom ruleset by <paramref name="id"/>.</summary>
        public bool TryGetById(string id, out RulesetEntry entry)
        {
            entry = null!;
            if (string.IsNullOrWhiteSpace(id))
                return false;

            string trimmed = id.Trim();
            if (BuiltInIndex.TryGetValue(trimmed, out int bi))
            {
                var b = BuiltIns[bi];
                entry = new RulesetEntry(b.Id, IsBuiltIn: true, FilePath: null, b.FunctionalHash, b.Definition.Clone());
                return true;
            }

            if (!IsValidCustomId(trimmed) || !TryGetSafeRulesetsDirectory(out string canonicalDirPrefix))
                return false;

            string candidate = Path.Combine(RulesetsDirectory, trimmed + FileExtension);
            if (TryLoadContainedEntry(candidate, canonicalDirPrefix, out var loaded) && loaded is not null)
            {
                entry = loaded;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Looks up a ruleset by full 64-character SHA-256 behavioral hash or 12+ character prefix (case-insensitive).
        /// Built-in templates take precedence over custom files with the same functional hash.
        /// </summary>
        public bool TryFindByFunctionalHash(string hash, out RulesetEntry entry)
        {
            entry = null!;
            if (string.IsNullOrWhiteSpace(hash))
                return false;

            string needle = hash.Trim();
            if (needle.Length < CustomRulesetDefinition.ShortFunctionalHashLength)
                return false;

            var all = ListAll();
            for (int i = 0; i < all.Count; i++)
            {
                var candidate = all[i];
                if (string.Equals(candidate.FunctionalHash, needle, StringComparison.OrdinalIgnoreCase)
                    || candidate.FunctionalHash.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                {
                    entry = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Clones an existing built-in or custom ruleset into a new editable <c>.ruleset</c> file. The copy takes
        /// <paramref name="description"/> instead of the source's when one is given.
        /// </summary>
        public RulesetEntry Clone(string sourceId, string newName, string? description = null)
        {
            if (IsRhythmJudgeId(sourceId))
                throw new InvalidOperationException($"ERR_RULESET_NOT_CLONABLE: ruleset '{sourceId}' cannot be copied.");
            if (!TryGetById(sourceId, out var source))
                throw new KeyNotFoundException($"ERR_RULESET_NOT_FOUND: ruleset '{sourceId}' was not found.");

            string resolvedName = newName?.Trim() ?? "";

            var cloned = source.Definition.Clone(resolvedName);
            if (description != null) cloned.Description = description;
            var validation = cloned.Validate();
            if (!validation.IsValid)
            {
                string detail = string.Join("; ", validation.Errors.Select(e => $"{e.Code}: {e.Message}"));
                throw new InvalidOperationException($"ERR_RULESET_INVALID: {detail}");
            }

            lock (ioLock)
            {
                EnsureDirectory();
                string stem = AllocateUniqueStem(resolvedName);
                return WriteCustomAtomically(stem, cloned);
            }
        }

        /// <summary>Validates and atomically saves <paramref name="updated"/> under custom <paramref name="id"/>.</summary>
        public RulesetEntry SaveCustom(string id, CustomRulesetDefinition updated)
        {
            ArgumentNullException.ThrowIfNull(updated);
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("ERR_RULESET_INVALID_ID: ruleset id cannot be empty.", nameof(id));

            string trimmed = id.Trim();
            if (IsBuiltInId(trimmed))
                throw new InvalidOperationException($"ERR_RULESET_BUILTIN_IMMUTABLE: built-in ruleset '{trimmed}' cannot be modified.");

            if (!IsValidCustomId(trimmed))
                throw new ArgumentException($"ERR_RULESET_INVALID_ID: '{trimmed}' is not a valid custom ruleset identifier.", nameof(id));

            var copy = updated.Clone();
            var validation = copy.Validate();
            if (!validation.IsValid)
            {
                string detail = string.Join("; ", validation.Errors.Select(e => $"{e.Code}: {e.Message}"));
                throw new InvalidOperationException($"ERR_RULESET_INVALID: {detail}");
            }

            lock (ioLock)
            {
                EnsureDirectory();
                return WriteCustomAtomically(trimmed, copy);
            }
        }

        /// <summary>Deletes a custom ruleset file; refuses deletion of built-in defaults.</summary>
        public bool DeleteCustom(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("ERR_RULESET_INVALID_ID: ruleset id cannot be empty.", nameof(id));

            string trimmed = id.Trim();
            if (IsBuiltInId(trimmed))
                throw new InvalidOperationException($"ERR_RULESET_BUILTIN_IMMUTABLE: built-in ruleset '{trimmed}' cannot be deleted.");

            if (!IsValidCustomId(trimmed))
                throw new ArgumentException($"ERR_RULESET_INVALID_ID: '{trimmed}' is not a valid custom ruleset identifier.", nameof(id));

            lock (ioLock)
            {
                if (!TryGetSafeRulesetsDirectory(out string canonicalDirPrefix))
                    return false;

                string target = Path.Combine(RulesetsDirectory, trimmed + FileExtension);
                if (!IsPathContained(target, canonicalDirPrefix) || !File.Exists(target))
                    return false;

                var info = new FileInfo(target);
                if (IsReparsePoint(info))
                    throw new IOException("ERR_RULESET_SYMLINK_REJECTED: cannot delete symbolic-link ruleset file.");

                File.Delete(target);
                var current = EnsurePinnedLoadedUnlocked();
                if (current.Contains(trimmed))
                {
                    var next = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
                    next.Remove(trimmed);
                    WritePinnedAtomicallyUnlocked(next);
                    pinnedCache = next;
                }
                return true;
            }
        }

        /// <summary>
        /// Validates and imports an external <c>.ruleset</c> JSON file into <see cref="RulesetsDirectory"/>.
        /// Rejects path traversal segments, symlinks, files exceeding 1 MiB, malformed JSON, and invalid rulesets.
        /// </summary>
        public RulesetImportResult TryImportFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0') >= 0)
                return new(false, null, "ERR_RULESET_IMPORT_PATH_INVALID", "Import path is empty or invalid.");

            if (ContainsTraversalSegment(path))
                return new(false, null, "ERR_RULESET_IMPORT_TRAVERSAL", "Import path must not contain relative parent ('..') traversal segments.");

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return new(false, null, "ERR_RULESET_IMPORT_PATH_INVALID", "Import path could not be resolved.");
            }

            if (!File.Exists(fullPath))
                return new(false, null, "ERR_RULESET_IMPORT_NOT_FOUND", "Ruleset file does not exist.");

            string jsonText;
            try
            {
                var info = new FileInfo(fullPath);
                if (IsReparsePoint(info))
                    return new(false, null, "ERR_RULESET_IMPORT_SYMLINK_REJECTED", "Symbolic links cannot be imported as ruleset files.");

                if (info.Length <= 0 || info.Length > MaxRulesetBytes)
                    return new(false, null, "ERR_RULESET_IMPORT_SIZE_INVALID", $"Ruleset file size must be between 1 byte and {MaxRulesetBytes} bytes.");

                using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] bytes = ReadBoundedBytes(stream, MaxRulesetBytes);
                jsonText = Encoding.UTF8.GetString(bytes);
            }
            catch (InvalidDataException ex)
            {
                return new(false, null, "ERR_RULESET_IMPORT_SIZE_INVALID", ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(false, null, "ERR_RULESET_IMPORT_IO_ERROR", ex.Message);
            }

            CustomRulesetDefinition definition;
            try
            {
                definition = CustomRulesetDefinition.FromJson(jsonText);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return new(false, null, "ERR_RULESET_IMPORT_INVALID_JSON", ex.Message);
            }

            var validation = definition.Validate();
            if (!validation.IsValid)
            {
                string detail = string.Join("; ", validation.Errors.Select(e => $"{e.Code}: {e.Message}"));
                return new(false, null, "ERR_RULESET_IMPORT_VALIDATION_FAILED", detail);
            }

            try
            {
                lock (ioLock)
                {
                    EnsureDirectory();
                    string stem = AllocateUniqueStem(definition.Name);
                    var entry = WriteCustomAtomically(stem, definition);
                    return new(true, entry, null, null);
                }
            }
            // Keep "||": an "or" pattern here can leave the lock held (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return new(false, null, "ERR_RULESET_IMPORT_SAVE_FAILED", ex.Message);
            }
        }

        private HashSet<string> EnsurePinnedLoadedUnlocked()
        {
            if (pinnedCache != null)
                return pinnedCache;

            var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!TryGetSafeRulesetsDirectory(out string canonicalDirPrefix))
            {
                pinnedCache = loaded;
                return loaded;
            }

            string path = PinnedFilePath;
            if (!IsPathContained(path, canonicalDirPrefix) || !File.Exists(path))
            {
                pinnedCache = loaded;
                return loaded;
            }

            try
            {
                var info = new FileInfo(path);
                if (!IsReparsePoint(info) && info.Length > 0 && info.Length <= MaxPinnedBytes)
                {
                    byte[] bytes;
                    using (var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
                        bytes = ReadBoundedBytes(stream, MaxPinnedBytes);

                    var ids = JsonSerializer.Deserialize<List<string>>(Encoding.UTF8.GetString(bytes));
                    if (ids != null)
                    {
                        for (int i = 0; i < ids.Count; i++)
                        {
                            string? raw = ids[i];
                            if (!string.IsNullOrWhiteSpace(raw))
                                loaded.Add(CurrentRulesetId(raw.Trim()));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                loaded.Clear();
            }

            pinnedCache = loaded;
            return loaded;
        }

        private void WritePinnedAtomicallyUnlocked(HashSet<string> pinned)
        {
            EnsureDirectory();
            string targetPath = PinnedFilePath;
            if (File.Exists(targetPath) && IsReparsePoint(new FileInfo(targetPath)))
                throw new IOException("ERR_RULESET_SYMLINK_REJECTED: pinned.json cannot be a symbolic link.");

            var sorted = pinned.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
            string json = JsonSerializer.Serialize(sorted, CustomRulesetDefinition.JsonOptions);
            byte[] utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
            if (utf8.Length > MaxPinnedBytes)
                throw new InvalidDataException($"ERR_RULESET_PINNED_SIZE_INVALID: pinned rulesets file exceeds {MaxPinnedBytes} bytes.");

            string partPath = Path.Combine(RulesetsDirectory, $".pinned.{Guid.NewGuid():N}.part");
            try
            {
                using (var fs = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(utf8, 0, utf8.Length);
                    fs.Flush(flushToDisk: true);
                }
                MovePinned(partPath, targetPath, true);
            }
            catch
            {
                TryDeleteQuietly(partPath);
                throw;
            }
        }

        private RulesetEntry WriteCustomAtomically(string stem, CustomRulesetDefinition definition)
        {
            string json = definition.ToJson();
            byte[] utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
            if (utf8.Length == 0 || utf8.Length > MaxRulesetBytes)
                throw new InvalidDataException($"ERR_RULESET_SIZE_INVALID: serialized ruleset exceeds {MaxRulesetBytes} bytes.");

            string targetPath = Path.Combine(RulesetsDirectory, stem + FileExtension);
            string partPath = Path.Combine(RulesetsDirectory, $".{stem}.{Guid.NewGuid():N}.part");
            try
            {
                using (var fs = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(utf8, 0, utf8.Length);
                    fs.Flush(flushToDisk: true);
                }

                FileReplacement.Move(partPath, targetPath, overwrite: true);
            }
            catch
            {
                TryDeleteQuietly(partPath);
                throw;
            }

            return new RulesetEntry(
                stem,
                IsBuiltIn: false,
                targetPath,
                definition.CalculateFunctionalHash(),
                definition.Clone());
        }

        private string AllocateUniqueStem(string? name)
        {
            string baseStem = SanitizeStem(name);
            string candidate = baseStem;
            int suffix = 2;
            while (IsBuiltInId(candidate) || File.Exists(Path.Combine(RulesetsDirectory, candidate + FileExtension)))
            {
                string tag = $"-{suffix}";
                int maxPrefix = Math.Max(1, MaxFileNameStemLength - tag.Length);
                string prefix = baseStem.Length > maxPrefix ? baseStem[..maxPrefix].TrimEnd('-', '_', '.') : baseStem;
                if (prefix.Length == 0) prefix = FallbackStem;
                candidate = prefix + tag;
                suffix++;
            }
            return candidate;
        }

        private bool TryGetSafeRulesetsDirectory(out string canonicalDirPrefix)
        {
            canonicalDirPrefix = "";
            if (!Directory.Exists(RulesetsDirectory))
                return false;

            var dirInfo = new DirectoryInfo(RulesetsDirectory);
            if (IsReparsePoint(dirInfo))
                return false;

            canonicalDirPrefix = WithTrailingSeparator(Path.GetFullPath(dirInfo.FullName));
            return true;
        }

        private bool TryLoadContainedEntry(string candidatePath, string canonicalDirPrefix, out RulesetEntry? entry)
        {
            entry = null;
            if (!IsPathContained(candidatePath, canonicalDirPrefix) || !File.Exists(candidatePath))
                return false;

            try
            {
                var info = new FileInfo(candidatePath);
                if (IsReparsePoint(info))
                    return false;
                if (info.Length <= 0 || info.Length > MaxRulesetBytes)
                    return false;

                string stem = Path.GetFileNameWithoutExtension(info.Name);
                if (!IsValidCustomId(stem))
                    return false;

                byte[] bytes;
                using (var stream = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
                    bytes = ReadBoundedBytes(stream, MaxRulesetBytes);

                var def = CustomRulesetDefinition.FromJson(Encoding.UTF8.GetString(bytes));
                if (!def.Validate().IsValid)
                    return false;

                entry = new RulesetEntry(stem, IsBuiltIn: false, info.FullName, def.CalculateFunctionalHash(), def);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            {
                return false;
            }
        }

        private static bool IsBuiltInId(string id) =>
            BuiltInIndex.ContainsKey(id) || id.StartsWith(BuiltInIdPrefix, StringComparison.OrdinalIgnoreCase);

        private static bool IsValidCustomId(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > MaxFileNameStemLength || id[0] == '.')
                return false;
            if (id is "." or ".." || IsBuiltInId(id))
                return false;
            for (int i = 0; i < id.Length; i++)
            {
                char ch = id[i];
                if (char.IsControl(ch) || ch is '/' or '\\' or ':' || InvalidFileChars.Contains(ch))
                    return false;
            }
            return true;
        }

        private static string SanitizeStem(string? rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return FallbackStem;

            var sb = new StringBuilder(Math.Min(rawName.Length, MaxFileNameStemLength));
            bool prevDash = false;
            for (int i = 0; i < rawName.Length && sb.Length < MaxFileNameStemLength; i++)
            {
                char ch = rawName[i];
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(char.ToLowerInvariant(ch));
                    prevDash = false;
                }
                else if ((char.IsWhiteSpace(ch) || ch is '-' or '_') && sb.Length > 0 && !prevDash)
                {
                    sb.Append('-');
                    prevDash = true;
                }
            }

            string cleaned = sb.ToString().Trim('-', '.', '_');
            return cleaned.Length == 0 || cleaned is "." or ".." ? FallbackStem : cleaned;
        }

        private static bool ContainsTraversalSegment(string path)
        {
            string[] segments = path.Split(new[] { '/', '\\' }, StringSplitOptions.None);
            for (int i = 0; i < segments.Length; i++)
            {
                if (segments[i] == "..")
                    return true;
            }
            return false;
        }

        private static bool IsPathContained(string candidatePath, string canonicalDirPrefix)
        {
            var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string full = Path.GetFullPath(candidatePath);
            return full.StartsWith(canonicalDirPrefix, cmp);
        }

        private static byte[] ReadBoundedBytes(Stream stream, long maxBytes)
        {
            using var ms = new MemoryStream();
            byte[] buffer = new byte[32 * 1024];
            long total = 0L;
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    throw new InvalidDataException($"ERR_RULESET_SIZE_INVALID: ruleset file exceeds {maxBytes} bytes.");
                ms.Write(buffer, 0, read);
            }
            if (total <= 0)
                throw new InvalidDataException("ERR_RULESET_SIZE_INVALID: ruleset file cannot be empty.");
            return ms.ToArray();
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

        private static void TryDeleteQuietly(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private static (string Id, CustomRulesetDefinition Definition, string FunctionalHash)[] BuildBuiltIns()
        {
            var entries = new (string Id, CustomRulesetDefinition Def)[]
            {
                (IdTypingRhythmJudge, CustomRulesetPresets.RhythmJudge(RhythmJudgeRules.DefaultLevel, GameMode.Typing)),
                (IdTypingStandardJ4, CustomRulesetPresets.TypingStandard(4)),
                (IdVsrgRhythmJudge, CustomRulesetPresets.RhythmJudge(RhythmJudgeRules.DefaultLevel, GameMode.Vsrg)),
                (IdVsrgContinuousJ4, CustomRulesetPresets.VsrgContinuous(4)),
                (IdVsrgContinuousJ5, CustomRulesetPresets.VsrgContinuous(5)),
                (IdVsrgContinuousJ6, CustomRulesetPresets.VsrgContinuous(6)),
                (IdVsrgContinuousJ7, CustomRulesetPresets.VsrgContinuous(7)),
                (IdVsrgContinuousJ8, CustomRulesetPresets.VsrgContinuous(8)),
                (IdVsrgContinuousJ9, CustomRulesetPresets.VsrgContinuous(9)),
                (IdVsrgTimedOd8, CustomRulesetPresets.VsrgTimedOd(8.0)),
                (IdVsrgTimedOd9, CustomRulesetPresets.VsrgTimedOd(9.0)),
                (IdVsrgTimedOd10, CustomRulesetPresets.VsrgTimedOd(10.0))
            };

            var built = new (string Id, CustomRulesetDefinition Definition, string FunctionalHash)[entries.Length];
            for (int i = 0; i < entries.Length; i++)
                built[i] = (entries[i].Id, entries[i].Def, entries[i].Def.CalculateFunctionalHash());
            return built;
        }

        private static Dictionary<string, int> BuildBuiltInIndex()
        {
            var map = new Dictionary<string, int>(BuiltIns.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < BuiltIns.Length; i++)
                map[BuiltIns[i].Id] = i;
            return map;
        }
    }
}
