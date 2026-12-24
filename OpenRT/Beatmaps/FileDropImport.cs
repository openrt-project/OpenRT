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

    /// <param name="Source">The dropped path.</param>
    /// <param name="Destination">Where the file is now (also for <see cref="DropOutcome.AlreadyPresent"/>); null when nothing was kept.</param>
    /// <param name="MapsetId">A chart's mapset id, to find it in the library even when a newer copy elsewhere wins.</param>
    /// <param name="Error">Why it was not imported, for <see cref="DropOutcome.Unreadable"/> and <see cref="DropOutcome.Failed"/>.</param>
    public sealed record DroppedFile(string Source, DropKind Kind, DropOutcome Outcome, string? Destination = null, string? MapsetId = null, string? Error = null)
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
            string? rulesetsDirectory = null)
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
                    results.AddRange(inside.Select(file => ImportFile(file, chartsDirectory, skinsDirectory, effectiveStoryboardsDir, effectiveRulesetsDir)));
                }
                else
                {
                    results.Add(ImportFile(path, chartsDirectory, skinsDirectory, effectiveStoryboardsDir, effectiveRulesetsDir));
                }
            }
            return results;
        }

        /// <summary>A short summary for a notice ("2 charts added, 1 already in the library"); empty when nothing was dropped.</summary>
        public static string Summarize(IReadOnlyCollection<DroppedFile> results)
        {
            var parts = new List<string>();
            void Count(DropKind kind, DropOutcome outcome, string singular, string plural, string verb)
            {
                int n = results.Count(r => r.Kind == kind && r.Outcome == outcome);
                if (n > 0) parts.Add($"{n} {(n == 1 ? singular : plural)} {verb}");
            }
            Count(DropKind.Chart, DropOutcome.Added, "chart", "charts", "added");
            Count(DropKind.Chart, DropOutcome.Replaced, "chart", "charts", "updated");
            Count(DropKind.Chart, DropOutcome.AlreadyPresent, "chart", "charts", "already in the library");
            Count(DropKind.Skin, DropOutcome.Added, "skin", "skins", "added");
            Count(DropKind.Skin, DropOutcome.Replaced, "skin", "skins", "updated");
            Count(DropKind.Skin, DropOutcome.AlreadyPresent, "skin", "skins", "already installed");
            Count(DropKind.Storyboard, DropOutcome.Added, "storyboard", "storyboards", "added");
            Count(DropKind.Storyboard, DropOutcome.Replaced, "storyboard", "storyboards", "updated");
            Count(DropKind.Storyboard, DropOutcome.AlreadyPresent, "storyboard", "storyboards", "already installed");
            Count(DropKind.Ruleset, DropOutcome.Added, "ruleset", "rulesets", "added");
            Count(DropKind.Ruleset, DropOutcome.Replaced, "ruleset", "rulesets", "updated");
            Count(DropKind.Ruleset, DropOutcome.AlreadyPresent, "ruleset", "rulesets", "already installed");
            int problems = results.Count(r => r.Outcome is DropOutcome.Unreadable or DropOutcome.Failed or DropOutcome.Unsupported);
            if (problems > 0) parts.Add($"{problems} not imported");
            return string.Join(", ", parts);
        }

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

        private static DroppedFile ImportFile(string source, string chartsDirectory, string skinsDirectory, string storyboardsDirectory, string rulesetsDirectory)
        {
            var kind = KindOf(source);
            if (kind == DropKind.Other || !File.Exists(source))
                return new DroppedFile(source, kind, DropOutcome.Unsupported);

            if (kind == DropKind.Ruleset)
                return ImportRuleset(source, rulesetsDirectory);

            if (kind == DropKind.Chart && string.Equals(Path.GetExtension(source), OszChartExtension, StringComparison.OrdinalIgnoreCase))
                return ImportOszChart(source, chartsDirectory);

            string? mapsetId = null;
            if (kind == DropKind.Chart)
            {
                var set = RtmParser.ReadArchive(source);
                // Reading a package for the library unpacks only what it needs, so a copy is checked as a whole first.
                if (set == null || set.Difficulties.Count == 0 || IsDamagedPackage(source))
                    return new DroppedFile(source, kind, DropOutcome.Unreadable, Error: "not a readable chart package");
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
                FileReplacement.Move(temporary, destination, overwrite: true);
                temporary = null;
                return new DroppedFile(source, kind, existing.Exists ? DropOutcome.Replaced : DropOutcome.Added, destination, mapsetId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_COPY_FAILED: {source} -> {destination}: {ex.Message}");
                // A locked destination (antivirus, a sync client) leaves the temporary copy behind.
                if (temporary != null)
                {
                    try { File.Delete(temporary); }
                    catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                }
                return new DroppedFile(source, kind, DropOutcome.Failed, Error: ex.Message);
            }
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
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: "file path is not allowed");
            }

            if (source.Split(new[] { '/', '\\' }, StringSplitOptions.None).Any(s => s == ".."))
            {
                Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_TRAVERSAL: rejected drop path with parent segment: {source}");
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: "file path is not allowed");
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
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Unreadable, Error: "file path is not allowed");
            }

            var pathCmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string? sourceDir = Path.GetDirectoryName(fullSource)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(sourceDir, fullRulesetsDir, pathCmp))
            {
                // A valid ruleset dropped straight from Rulesets/ is already installed; do not create a duplicate copy.
                if (ValidateExistingRuleset(fullSource, out string? existingError))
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
                return new DroppedFile(source, DropKind.Ruleset, DropOutcome.Failed, Error: "could not copy ruleset file");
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
            string playerError = errorCode switch
            {
                "ERR_RULESET_IMPORT_NOT_FOUND" => "ruleset file could not be found",
                "ERR_RULESET_IMPORT_SYMLINK_REJECTED" => "shortcut or link files cannot be imported",
                "ERR_RULESET_IMPORT_TRAVERSAL" or "ERR_RULESET_IMPORT_PATH_INVALID" => "file path is not allowed",
                "ERR_RULESET_IMPORT_SIZE_INVALID" => "ruleset file is empty or too large",
                "ERR_RULESET_IMPORT_INVALID_JSON" => "not a readable ruleset file",
                "ERR_RULESET_IMPORT_VALIDATION_FAILED" => "ruleset has invalid timing windows or settings",
                "ERR_RULESET_IMPORT_IO_ERROR" or "ERR_RULESET_IMPORT_SAVE_FAILED" => "could not copy ruleset file",
                _ => "not a valid ruleset file"
            };
            return new DroppedFile(source, DropKind.Ruleset, outcome, Error: playerError);
        }

        private static bool ValidateExistingRuleset(string fullPath, out string? error)
        {
            error = null;
            try
            {
                var info = new FileInfo(fullPath);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget != null)
                {
                    Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_SYMLINK_REJECTED: {fullPath}");
                    error = "shortcut or link files cannot be imported";
                    return false;
                }
                if (info.Length <= 0 || info.Length > RulesetLibrary.MaxRulesetBytes)
                {
                    Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_SIZE_INVALID: {fullPath}: {info.Length} bytes");
                    error = "ruleset file is empty or too large";
                    return false;
                }
                string text = File.ReadAllText(fullPath);
                var def = CustomRulesetDefinition.FromJson(text);
                var validation = def.Validate();
                if (!validation.IsValid)
                {
                    Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_VALIDATION_FAILED: {fullPath}: " + string.Join("; ", validation.Errors.Select(e => $"{e.Code}: {e.Message}")));
                    error = "ruleset has invalid timing windows or settings";
                    return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_RULESET_IMPORT_INVALID_JSON: {fullPath}: {ex.Message}");
                error = "not a readable ruleset file";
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

        private static DroppedFile ImportOszChart(string source, string chartsDirectory)
        {
            var preview = ChartImporterRegistry.Default.ImportFile(source);
            if (!preview.Succeeded || preview.Map == null)
            {
                string err = preview.Errors.Count > 0
                    ? $"{preview.Errors[0].Code}: {preview.Errors[0].Message}"
                    : "not a readable .osz chart archive";
                return new DroppedFile(source, DropKind.Chart, DropOutcome.Unreadable, Error: err);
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
                    string err = converted.Errors.Count > 0
                        ? $"{converted.Errors[0].Code}: {converted.Errors[0].Message}"
                        : "failed to convert .osz archive";
                    return new DroppedFile(source, DropKind.Chart, DropOutcome.Unreadable, Error: err);
                }

                File.SetLastWriteTimeUtc(temporary, sourceInfo.LastWriteTimeUtc);
                FileReplacement.Move(temporary, destination, overwrite: true);
                temporary = null;
                return new DroppedFile(source, DropKind.Chart, existing.Exists ? DropOutcome.Replaced : DropOutcome.Added, destination, mapsetId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
            {
                Console.WriteLine($"[WARN] ERR_DROP_IMPORT_FAILED: {source} -> {destination}: {ex.Message}");
                if (temporary != null)
                {
                    try { File.Delete(temporary); }
                    catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                }
                return new DroppedFile(source, DropKind.Chart, DropOutcome.Failed, Error: ex.Message);
            }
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
        private static string? SkinProblem(string path)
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
                    return $"not a readable .orts skin package ({ex.Message})";
                }
            }

            try
            {
                using var zip = ZipFile.OpenRead(path);
                return zip.GetEntry("skin.json") == null ? "skin.json is not at the archive's root" : null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return $"not a readable skin archive ({ex.Message})";
            }
        }

        /// <summary>Why a storyboard archive cannot be used, or null. Validates <c>.ortb</c> packages with <see cref="OrtbPackage.Read(string, OrtbLimits?)"/>.</summary>
        private static string? StoryboardProblem(string path)
        {
            try
            {
                OrtbLoadResult result = OrtbPackage.Read(path);
                if (result.Succeeded)
                    return null;
                string detail = result.Error != null ? $"{result.Error.Code}: {result.Error.Message}" : "invalid storyboard package";
                return $"not a readable .ortb storyboard package ({detail})";
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return $"not a readable .ortb storyboard package ({ex.Message})";
            }
        }
    }
}
