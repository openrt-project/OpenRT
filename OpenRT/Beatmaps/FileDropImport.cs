using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;

namespace OpenRT.Beatmaps
{
    /// <summary>What happened to one dropped file.</summary>
    public enum DropOutcome
    {
        /// <summary>Copied in; it was not there before.</summary>
        Added,

        /// <summary>Copied over an older file of the same name.</summary>
        Replaced,

        /// <summary>The same or a newer file of that name is already there; nothing was copied.</summary>
        AlreadyPresent,

        /// <summary>A chart, skin, storyboard, or ruleset file that cannot be read or fails validation.</summary>
        Unreadable,

        /// <summary>Not a chart (.rtm or .ortm), a skin (.rts or .orts), a storyboard (.ortb), or a ruleset (.ruleset), or a folder holding none.</summary>
        Unsupported,

        /// <summary>Copying failed (disk full, no permission, file in use).</summary>
        Failed
    }

    public enum DropKind
    {
        Chart,
        Skin,
        Storyboard,
        Ruleset,
        Other
    }

    /// <summary>Why a dropped file was not imported. The screen words it.</summary>
    public enum DropFault
    {
        /// <summary>A message of the system or of a reader, passed on as it is.</summary>
        Reported,
        ChartUnreadable,
        OrtsUnreadable,
        SkinFileMisplaced,
        RtsUnreadable,
        StoryboardUnreadable,
        OszUnreadable,
        OszUnconvertible,
        OszEmpty,
        OszOtherModes,
        OszAudioMissing,
        OszDamaged,
        OszUnwritten,
        RulesetMissing,
        RulesetLink,
        RulesetPath,
        RulesetSize,
        RulesetUnreadable,
        RulesetValues,
        RulesetUncopied,
        RulesetInvalid
    }

    /// <param name="Fault">What went wrong.</param>
    /// <param name="Detail">What the words name, a file or a message of the system or of a reader; null when they name nothing.</param>
    /// <param name="Code">The reader's error code, which players see in front of the words; null for most.</param>
    public sealed record DropReason(DropFault Fault, string? Detail = null, string? Code = null);

    /// <param name="Source">The dropped path.</param>
    /// <param name="Destination">Where the file is now (also for <see cref="DropOutcome.AlreadyPresent"/>); null when nothing was kept.</param>
    /// <param name="MapsetId">A chart's mapset id, to find it in the library even when a newer copy elsewhere wins.</param>
    /// <param name="Error">Why it was not imported, for <see cref="DropOutcome.Unreadable"/> and <see cref="DropOutcome.Failed"/>.</param>
    public sealed record DroppedFile(string Source, DropKind Kind, DropOutcome Outcome, string? Destination = null, string? MapsetId = null, DropReason? Error = null)
    {
        /// <summary>Whether the file was copied, so the library or skin list must be read again.</summary>
        public bool Copied => Outcome is DropOutcome.Added or DropOutcome.Replaced;
    }

    /// <summary>
    /// Imports files dropped onto the game window: chart packages (.rtm and .ortm) go into the <c>Beatmaps/</c> folder,
    /// skins (.rts and .orts) into <c>Skins/</c>, standalone storyboards (.ortb) into <c>Storyboards/</c>, and custom
    /// rulesets (.ruleset) into <c>Rulesets/</c>. A dropped folder brings its own supported packages (not its subfolders).
    /// A file replaces one of the same name only when it is newer, so dropping an old copy never loses a newer package.
    /// Files are checked before they are copied and copied through a temporary file, so a failed copy leaves no half-written archive.
    /// </summary>
    public static class FileDropImport
    {
        public const string ChartExtension = ".rtm";
        public const string OrtmChartExtension = ".ortm";
        public const string OszChartExtension = Formats.Importers.ManiaChartImporter.ArchiveExtension;
        public const string SkinExtension = ".rts";
        public const string OrtsSkinExtension = ".orts";
        public const string StoryboardExtension = OrtbPackage.Extension;
        public const string RulesetExtension = RulesetLibrary.FileExtension;

        /// <summary>Imports <paramref name="paths"/>; one result per file (a folder yields one per supported package in it). Never throws.</summary>
        public static List<DroppedFile> Import(
            IEnumerable<string> paths,
            string chartsDirectory,
            string skinsDirectory,
            string? storyboardsDirectory = null,
            string? rulesetsDirectory = null) =>
            Import(paths, chartsDirectory, skinsDirectory, storyboardsDirectory, rulesetsDirectory, written: null);

        /// <param name="written">Called with the path of each temporary file before it takes the place of its file.</param>
        internal static List<DroppedFile> Import(
            IEnumerable<string> paths,
            string chartsDirectory,
            string skinsDirectory,
            string? storyboardsDirectory,
            string? rulesetsDirectory,
            Action<string>? written)
        {
            string defaultRoot = Path.GetDirectoryName(Path.GetFullPath(chartsDirectory)) ?? chartsDirectory;
            string effectiveStoryboardsDir = string.IsNullOrWhiteSpace(storyboardsDirectory)
                ? Path.Combine(defaultRoot, "Storyboards")
                : storyboardsDirectory;
            string effectiveRulesetsDir = string.IsNullOrWhiteSpace(rulesetsDirectory)
                ? Path.Combine(defaultRoot, RulesetLibrary.RulesetsFolderName)
                : rulesetsDirectory;
            var results = new List<DroppedFile>();
            foreach (string path in paths)
            {
                if (Directory.Exists(path))
                {
                    var inside = FilesIn(path);
                    if (inside.Count == 0) results.Add(new DroppedFile(path, DropKind.Other, DropOutcome.Unsupported));
                    results.AddRange(inside.Select(One));
                }
                else
                {
                    results.Add(One(path));
                }
            }
            return results;

            DroppedFile One(string file)
            {
                try
                {
                    return ImportFile(file, chartsDirectory, skinsDirectory, effectiveStoryboardsDir, effectiveRulesetsDir, written);
                }
                catch (OutOfMemoryException ex)
                {
                    // A file too large for the memory counts as unreadable, and the other files of the drop still arrive.
                    Console.WriteLine($"[WARN] ERR_DROP_IMPORT_TOO_LARGE: {file}: {ex.Message}");
                    return new DroppedFile(file, KindOf(file), DropOutcome.Unreadable, Error: Unreadable(file, ex.Message));
                }
            }
        }

        private static DropReason Unreadable(string file, string detail) => Path.GetExtension(file).ToLowerInvariant() switch
        {
            OszChartExtension => new DropReason(DropFault.OszUnreadable),
            OrtsSkinExtension => new DropReason(DropFault.OrtsUnreadable, detail),
            SkinExtension => new DropReason(DropFault.RtsUnreadable, detail),
            StoryboardExtension => new DropReason(DropFault.StoryboardUnreadable, detail),
            RulesetExtension => new DropReason(DropFault.RulesetUnreadable),
            _ => new DropReason(DropFault.ChartUnreadable)
        };

        private static List<string> FilesIn(string folder)
        {
            try
            {
                return Directory.EnumerateFiles(folder)
                    .Where(f => KindOf(f) != DropKind.Other)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_FOLDER_UNREADABLE: {folder}: {ex.Message}");
                return new List<string>();
            }
        }

        private static DropKind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ChartExtension or OrtmChartExtension or OszChartExtension => DropKind.Chart,
            SkinExtension or OrtsSkinExtension => DropKind.Skin,
            StoryboardExtension => DropKind.Storyboard,
            RulesetExtension => DropKind.Ruleset,
            _ => DropKind.Other
        };

        private static DroppedFile ImportFile(
            string source,
            string chartsDirectory,
            string skinsDirectory,
            string storyboardsDirectory,
            string rulesetsDirectory,
            Action<string>? written)
        {
            var kind = KindOf(source);
            if (kind == DropKind.Other || !File.Exists(source))
                return new DroppedFile(source, kind, DropOutcome.Unsupported);

            if (kind == DropKind.Ruleset)
                return ImportRuleset(source, rulesetsDirectory);

            if (kind == DropKind.Chart && string.Equals(Path.GetExtension(source), OszChartExtension, StringComparison.OrdinalIgnoreCase))
                return ImportOszChart(source, chartsDirectory, written);

            string? mapsetId = null;
            if (kind == DropKind.Chart)
            {
                var set = RtmParser.ReadArchive(source);
                // Reading a package for the library unpacks only what it needs, so a copy is checked as a whole first.
                if (set == null || set.Difficulties.Count == 0 || IsDamagedPackage(source))
                    return new DroppedFile(source, kind, DropOutcome.Unreadable, Error: new DropReason(DropFault.ChartUnreadable));
                mapsetId = set.Meta.MapsetId;
            }
            else if (kind == DropKind.Skin)
            {
                if (SkinProblem(source) is { } problem)
                    return new DroppedFile(source, kind, DropOutcome.Unreadable, Error: problem);
            }
            else if (StoryboardProblem(source) is { } sbProblem)
            {
                return new DroppedFile(source, kind, DropOutcome.Unreadable, Error: sbProblem);
            }

            string destination = "";
            string? temporary = null;
            try
            {
                destination = kind switch
                {
                    DropKind.Chart => ChartDestination(chartsDirectory, Path.GetFileName(source), mapsetId),
                    DropKind.Skin => Path.GetFullPath(Path.Combine(skinsDirectory, Path.GetFileName(source))),
                    _ => Path.GetFullPath(Path.Combine(storyboardsDirectory, Path.GetFileName(source)))
                };
                var sourceInfo = new FileInfo(source);
                if (string.Equals(sourceInfo.FullName, destination, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    return new DroppedFile(source, kind, DropOutcome.AlreadyPresent, destination, mapsetId);

                var existing = new FileInfo(destination);
                if (existing.Exists && existing.LastWriteTimeUtc >= sourceInfo.LastWriteTimeUtc && !IsDamagedPackage(destination))
                    return new DroppedFile(source, kind, DropOutcome.AlreadyPresent, destination, mapsetId);

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                temporary = $"{destination}.{Guid.NewGuid():N}.part";
                File.Copy(source, temporary, overwrite: true);
                // The copy's time decides later "is this newer" checks, so it keeps the dropped file's time.
                File.SetLastWriteTimeUtc(temporary, sourceInfo.LastWriteTimeUtc);
                written?.Invoke(temporary);
                FileReplacement.Move(temporary, destination, overwrite: true);
                temporary = null;
                return new DroppedFile(source, kind, existing.Exists ? DropOutcome.Replaced : DropOutcome.Added, destination, mapsetId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_COPY_FAILED: {source} -> {destination}: {ex.Message}");
                return new DroppedFile(source, kind, DropOutcome.Failed, Error: new DropReason(DropFault.Reported, ex.Message));
            }
            finally
            {
                // A locked destination (antivirus, a sync client) leaves the temporary copy behind, and so does running out
                // of memory, which the caller handles.
                RemoveTemporary(temporary);
            }
        }

        private static void RemoveTemporary(string? temporary)
        {
            if (temporary == null) return;
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }

        // An installed package that is damaged is replaced by a dropped copy, however new its file is. One that is only
        // busy or may not be read is not known to be damaged, so it is left as it is.
        internal static bool IsDamagedPackage(string path)
        {
            if (!RtmParser.IsOrtmArchive(path)) return false;
            try
            {
                using var package = PackageArchive.Open(path);
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_IMPORT_FAILED: {path}: {ex.Message}");
                return MeansDamage(ex);
            }
        }

        // A file that ends too early is damaged, although .NET counts that among the errors of reading.
        internal static bool MeansDamage(Exception ex) => ex is InvalidDataException || ex is EndOfStreamException;

        private static DroppedFile ImportRuleset(string source, string rulesetsDirectory)
        {
            if (string.IsNullOrWhiteSpace(source) || source.IndexOf('\0') >= 0)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_PATH_INVALID: empty or invalid drop path.");
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: new DropReason(DropFault.RulesetPath));
            }

            if (source.Split(new[] { '/', '\\' }, StringSplitOptions.None).Any(s => s == ".."))
            {
                Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_TRAVERSAL: rejected drop path with parent segment: {source}");
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: new DropReason(DropFault.RulesetPath));
            }

            string fullRulesetsDir;
            string fullSource;
            try
            {
                fullRulesetsDir = Path.GetFullPath(rulesetsDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                fullSource = Path.GetFullPath(source);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_PATH_INVALID: {source}: {ex.Message}");
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: new DropReason(DropFault.RulesetPath));
            }

            var pathCmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string? sourceDir = Path.GetDirectoryName(fullSource)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(sourceDir, fullRulesetsDir, pathCmp))
            {
                // A valid ruleset dropped straight from Rulesets/ is already installed; do not create a duplicate copy.
                if (ValidateExistingRuleset(fullSource, out DropReason? existingError))
                    return new DroppedFile(source, DropKind.Ruleset, DropOutcome.AlreadyPresent, fullSource);
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: existingError);
            }

            string? parentDir = Path.GetDirectoryName(fullRulesetsDir);
            string leafName = Path.GetFileName(fullRulesetsDir);
            if (!string.IsNullOrEmpty(parentDir) && string.Equals(leafName, RulesetLibrary.RulesetsFolderName, pathCmp))
            {
                var library = new RulesetLibrary(parentDir);
                var result = library.TryImportFile(source);
                if (result.Success && result.Entry != null)
                    return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Added, result.Entry.FilePath);

                return FailedRulesetDrop(source, result.ErrorCode, result.ErrorMessage);
            }

            // Custom rulesetsDirectory with a non-standard folder name: validate with RulesetLibrary rules and stage atomically.
            string tempRoot = Path.Combine(Path.GetTempPath(), "openrt-ruleset-drop-" + Guid.NewGuid().ToString("N"));
            try
            {
                var staging = new RulesetLibrary(tempRoot);
                var staged = staging.TryImportFile(source);
                if (!staged.Success || staged.Entry?.FilePath == null)
                    return FailedRulesetDrop(source, staged.ErrorCode, staged.ErrorMessage);

                Directory.CreateDirectory(fullRulesetsDir);
                string fileName = Path.GetFileName(staged.Entry.FilePath);
                string destination = UniqueFileDestination(fullRulesetsDir, fileName);
                string? temporary = $"{destination}.{Guid.NewGuid():N}.part";
                try
                {
                    File.Copy(staged.Entry.FilePath, temporary, overwrite: true);
                    FileReplacement.Move(temporary, destination, overwrite: true);
                    temporary = null;
                }
                finally
                {
                    if (temporary != null)
                    {
                        try { File.Delete(temporary); }
                        catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                    }
                }
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Added, destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_RULESET_FAILED: {source}: {ex.Message}");
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Failed, Error: new DropReason(DropFault.RulesetUncopied));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            }
        }

        private static DroppedFile FailedRulesetDrop(string source, string? errorCode, string? errorMessage)
        {
            Console.WriteLine($"[WARN] {errorCode ?? "ERR_RULESET_IMPORT_FAILED"}: {source}: {errorMessage}");
            var outcome = errorCode switch
            {
                "ERR_RULESET_IMPORT_NOT_FOUND" => DropOutcome.Unsupported,
                "ERR_RULESET_IMPORT_IO_ERROR" or "ERR_RULESET_IMPORT_SAVE_FAILED" => DropOutcome.Failed,
                _ => DropOutcome.Unreadable
            };
            var fault = errorCode switch
            {
                "ERR_RULESET_IMPORT_NOT_FOUND" => DropFault.RulesetMissing,
                "ERR_RULESET_IMPORT_SYMLINK_REJECTED" => DropFault.RulesetLink,
                "ERR_RULESET_IMPORT_TRAVERSAL" or "ERR_RULESET_IMPORT_PATH_INVALID" => DropFault.RulesetPath,
                "ERR_RULESET_IMPORT_SIZE_INVALID" => DropFault.RulesetSize,
                "ERR_RULESET_IMPORT_INVALID_JSON" => DropFault.RulesetUnreadable,
                "ERR_RULESET_IMPORT_VALIDATION_FAILED" => DropFault.RulesetValues,
                "ERR_RULESET_IMPORT_IO_ERROR" or "ERR_RULESET_IMPORT_SAVE_FAILED" => DropFault.RulesetUncopied,
                _ => DropFault.RulesetInvalid
            };
            return new DroppedFile(source, DropKind.Ruleset, outcome, Error: new DropReason(fault));
        }

        private static bool ValidateExistingRuleset(string fullPath, out DropReason? error)
        {
            error = null;
            try
            {
                var info = new FileInfo(fullPath);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget != null)
                {
                    Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_SYMLINK_REJECTED: {fullPath}");
                    error = new DropReason(DropFault.RulesetLink);
                    return false;
                }
                if (info.Length <= 0 || info.Length > RulesetLibrary.MaxRulesetBytes)
                {
                    Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_SIZE_INVALID: {fullPath}: {info.Length} bytes");
                    error = new DropReason(DropFault.RulesetSize);
                    return false;
                }
                string text = File.ReadAllText(fullPath);
                var def = CustomRulesetDefinition.FromJson(text);
                var validation = def.Validate();
                if (!validation.IsValid)
                {
                    Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_VALIDATION_FAILED: {fullPath}: " + string.Join("; ", validation.Errors.Select(e => $"{e.Code}: {e.Message}")));
                    error = new DropReason(DropFault.RulesetValues);
                    return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_INVALID_JSON: {fullPath}: {ex.Message}");
                error = new DropReason(DropFault.RulesetUnreadable);
                return false;
            }
        }

        private static string UniqueFileDestination(string directory, string fileName)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int n = 1; ; n++)
            {
                string candidate = Path.GetFullPath(Path.Combine(directory, n == 1 ? fileName : $"{stem}-{n}{ext}"));
                if (!File.Exists(candidate)) return candidate;
            }
        }

        private static DroppedFile ImportOszChart(string source, string chartsDirectory, Action<string>? written)
        {
            var preview = ChartImporterRegistry.Default.ImportFile(source);
            if (!preview.Succeeded || preview.Map == null)
            {
                return new DroppedFile(source, DropKind.Chart, DropOutcome.Unreadable, Error: OszReason(preview.Errors, DropFault.OszUnreadable));
            }

            string mapsetId = preview.Map.OnlineId ?? "";
            string ortmFileName = Path.GetFileNameWithoutExtension(source) + OrtmChartExtension;
            string destination = "";
            string? temporary = null;
            try
            {
                destination = ChartDestination(chartsDirectory, ortmFileName, mapsetId);
                var sourceInfo = new FileInfo(source);
                var existing = new FileInfo(destination);
                if (existing.Exists && existing.LastWriteTimeUtc >= sourceInfo.LastWriteTimeUtc && !IsDamagedPackage(destination))
                    return new DroppedFile(source, DropKind.Chart, DropOutcome.AlreadyPresent, destination, mapsetId);

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                temporary = $"{destination}.{Guid.NewGuid():N}.part";
                var converted = ChartImporterRegistry.Default.ConvertToOrtm(source, temporary);
                if (!converted.Succeeded)
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                    return new DroppedFile(source, DropKind.Chart, DropOutcome.Unreadable, Error: OszReason(converted.Errors, DropFault.OszUnconvertible));
                }

                File.SetLastWriteTimeUtc(temporary, sourceInfo.LastWriteTimeUtc);
                written?.Invoke(temporary);
                FileReplacement.Move(temporary, destination, overwrite: true);
                temporary = null;
                return new DroppedFile(source, DropKind.Chart, existing.Exists ? DropOutcome.Replaced : DropOutcome.Added, destination, mapsetId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_IMPORT_FAILED: {source} -> {destination}: {ex.Message}");
                return new DroppedFile(source, DropKind.Chart, DropOutcome.Failed, Error: new DropReason(DropFault.Reported, ex.Message));
            }
            finally
            {
                RemoveTemporary(temporary);
            }
        }

        // The importer's first error decides; one it does not name is shown in its own English words.
        private static DropReason OszReason(IReadOnlyList<OrtmDiagnostic> errors, DropFault unexplained)
        {
            if (errors.Count == 0) return new DropReason(unexplained);
            var error = errors[0];
            if (error.Fault is not { } fault) return new DropReason(DropFault.Reported, error.Message, error.Code);
            var said = fault.Kind switch
            {
                ImportFaultKind.NoCharts => DropFault.OszEmpty,
                ImportFaultKind.NoPlayableCharts => DropFault.OszOtherModes,
                ImportFaultKind.AudioMissing => DropFault.OszAudioMissing,
                ImportFaultKind.Unreadable => DropFault.OszDamaged,
                _ => DropFault.OszUnwritten
            };
            return new DropReason(said, fault.Value, error.Code);
        }

        /// <summary>
        /// Where a chart goes: its own file name, or "name (2).rtm" and up while that name holds a different set, so a
        /// dropped chart never overwrites another chart that happens to share its file name.
        /// </summary>
        private static string ChartDestination(string directory, string fileName, string? mapsetId)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName), extension = Path.GetExtension(fileName);
            for (int n = 1; ; n++)
            {
                string candidate = Path.GetFullPath(Path.Combine(directory, n == 1 ? fileName : $"{stem} ({n}){extension}"));
                if (!File.Exists(candidate) || RtmParser.ReadArchive(candidate)?.Meta.MapsetId == mapsetId) return candidate;
            }
        }

        /// <summary>Why a skin archive cannot be used, or null. Validates <c>.orts</c> packages with <see cref="OrtsPackage.Read"/> and checks <c>.rts</c> archives for a root <c>skin.json</c>.</summary>
        private static DropReason? SkinProblem(string path)
        {
            if (string.Equals(Path.GetExtension(path), OrtsSkinExtension, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    OrtsPackage.Read(path);
                    return null;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    return new DropReason(DropFault.OrtsUnreadable, ex.Message);
                }
            }

            try
            {
                using var zip = ZipFile.OpenRead(path);
                return zip.GetEntry("skin.json") == null ? new DropReason(DropFault.SkinFileMisplaced) : null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return new DropReason(DropFault.RtsUnreadable, ex.Message);
            }
        }

        /// <summary>Why a storyboard archive cannot be used, or null. Validates <c>.ortb</c> packages with <see cref="OrtbPackage.Read(string, OrtbLimits?)"/>.</summary>
        private static DropReason? StoryboardProblem(string path)
        {
            try
            {
                OrtbLoadResult result = OrtbPackage.Read(path);
                if (result.Succeeded)
                    return null;
                string? detail = result.Error != null ? $"{result.Error.Code}: {result.Error.Message}" : null;
                return new DropReason(DropFault.StoryboardUnreadable, detail);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return new DropReason(DropFault.StoryboardUnreadable, ex.Message);
            }
        }
    }
}
