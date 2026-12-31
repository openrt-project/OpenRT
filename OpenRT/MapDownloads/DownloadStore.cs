using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Storage;

namespace OpenRT.MapDownloads
{
    /// <summary>What a download that is not finished keeps on disk, to go on after the game has ended.</summary>
    internal sealed class JobRecord
    {
        public long Number { get; set; }
        public long Version { get; set; }
        public string Game { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";

        /// <summary>The identities of the listed charts, by which the library may have the map already.</summary>
        public List<string> Hashes { get; set; } = new();

        public long TotalBytes { get; set; }

        /// <summary>The place in the queue.</summary>
        public long Order { get; set; }

        public bool Paused { get; set; }
        /// <summary>Saved by its name, so that another order of the reasons changes nothing.</summary>
        [JsonConverter(typeof(StringEnumConverter))]
        public DownloadFailure? Failure { get; set; }

        /// <summary>Set before the map is handed to the import, so that a file left by an interrupted one is known as ours.</summary>
        public bool Importing { get; set; }

        /// <summary>The files of the version, once the server has named them. Their addresses are not kept.</summary>
        public List<JobFile> Files { get; set; } = new();
    }

    internal sealed class JobFile
    {
        public string Name { get; set; } = "";
        public long Bytes { get; set; }
        public string Sha256 { get; set; } = "";
    }

    /// <summary>A map this game downloaded and put into the library.</summary>
    /// <param name="File">The name of its file in the chart folder.</param>
    /// <param name="Bytes">The size the file had when it was written; with <paramref name="Sha256"/> it shows whether it was changed.</param>
    internal sealed record InstalledMap(long Map, long Version, string File, long Bytes, string Sha256);

    /// <summary>The list of installed maps as it is written.</summary>
    /// <param name="Format">Which form of the list this is; a later form has a higher number.</param>
    internal sealed record InstalledList(int Format, List<InstalledMap> Maps);

    /// <summary>Another window of the game holds the downloads.</summary>
    internal sealed class AnotherWindowException : IOException
    {
        public AnotherWindowException()
            : base("ERR_MAPS_ANOTHER_WINDOW: another window of the game holds the downloads")
        {
        }
    }

    /// <summary>
    /// The files of the downloads: one folder for each unfinished one below <c>.downloads</c> in the chart folder, which lies on
    /// the same drive as the library and is not searched for maps, and the list of installed maps.
    /// <see cref="Installed"/> and <see cref="Present"/> answer from memory and are safe on any thread; every other member
    /// reads or writes files, for a background thread only. One window of the game at a time writes any of it: the one that
    /// holds the lock file beside the list.
    /// </summary>
    internal sealed class DownloadStore : IDisposable
    {
        public const string FolderName = ".downloads";
        public const string JobFileName = "job.json";
        private const string FilesFolderName = "files";
        private const long MaxRecordBytes = 16 * 1024 * 1024;
        private const int ListFormat = 1;

        private readonly string chartsDirectory;
        private readonly string installedPath;
        private readonly IDownloadDisk disk;
        private readonly Action<string> log;
        private readonly object writing = new();
        private readonly object claiming = new();
        private FileStream? lockFile;
        // Why the lock file could not be held the last time it was asked for; null when it never failed or is held.
        private Exception? refusal;
        private bool closed;

        // Set when the list could not be read: what it holds is unknown, so it is never written over.
        private bool unread;

        // Never changed once another thread can see them: a writer puts a new one in their place.
        private volatile IReadOnlyDictionary<long, InstalledMap> installed = new Dictionary<long, InstalledMap>();
        private volatile IReadOnlyDictionary<long, InstalledMap> present = new Dictionary<long, InstalledMap>();

        /// <param name="installedPath">The file that lists the installed maps.</param>
        public DownloadStore(string chartsDirectory, string installedPath, IDownloadDisk disk, Action<string> log)
        {
            this.chartsDirectory = Path.GetFullPath(chartsDirectory);
            this.installedPath = installedPath;
            this.disk = disk;
            this.log = log;
        }

        public string ChartsDirectory => chartsDirectory;

        public string Root => Path.Combine(chartsDirectory, FolderName);

        public string JobFolder(long number) => Path.Combine(Root, number.ToString(CultureInfo.InvariantCulture));

        /// <summary>The folder of the downloaded files of a map, each named by its content, never by a name of the server.</summary>
        public string FilesFolder(long number) => Path.Combine(JobFolder(number), FilesFolderName);

        /// <summary>The folder of what is put together from the files for one version of a map.</summary>
        public string VersionFolder(long number, long version) =>
            Path.Combine(JobFolder(number), "v" + version.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// Removes what was put together for other versions of the map, which is of no more use and takes room, and a link that
        /// stands where the folder of this version is to be.
        /// </summary>
        public void ClearOtherVersions(long number, long version)
        {
            if (!Claim()) return;
            string keep = VersionFolder(number, version);
            foreach (var folder in new DirectoryInfo(JobFolder(number)).EnumerateDirectories("v*").ToList())
            {
                if (folder.FullName != keep || folder.LinkTarget != null) Delete(folder);
            }
        }

        /// <summary>Makes the folders of a download. A link standing in a folder's place is removed, not followed.</summary>
        public void Prepare(long number)
        {
            if (!Claim()) throw Refusal();
            disk.Accessing(JobFolder(number));
            foreach (string folder in new[] { Root, JobFolder(number), FilesFolder(number) })
            {
                var info = new DirectoryInfo(folder);
                if (info.LinkTarget != null) info.Delete();
                Directory.CreateDirectory(folder);
            }
        }

        /// <summary>What <see cref="Save"/> writes for <paramref name="job"/> as it is now.</summary>
        public static string Text(JobRecord job) => JsonConvert.SerializeObject(job);

        public void Save(long number, string text)
        {
            Prepare(number);
            Write(Path.Combine(JobFolder(number), JobFileName), text);
        }

        /// <summary>
        /// Writes the record only when no folder for this map already stands on disk, so a window that took the lock
        /// late never writes over a download another window left behind.
        /// </summary>
        public bool SaveNew(long number, string text)
        {
            if (!Claim()) throw Refusal();
            string jobFolder = JobFolder(number);
            disk.Accessing(jobFolder);
            var rootInfo = new DirectoryInfo(Root);
            if (rootInfo.LinkTarget != null) return false;
            var jobInfo = new DirectoryInfo(jobFolder);
            if (jobInfo.Exists || jobInfo.LinkTarget != null) return false;
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(jobFolder);
            try
            {
                Directory.CreateDirectory(FilesFolder(number));
                Write(Path.Combine(jobFolder, JobFileName), text);
                return true;
            }
            catch
            {
                Delete(new DirectoryInfo(jobFolder));
                throw;
            }
        }

        /// <summary>
        /// The unfinished downloads, in the order of the queue. What stands below <c>.downloads</c> and is none is removed, and so
        /// is the half-written copy an interrupted import left beside its map.
        /// </summary>
        public List<JobRecord> LoadJobs()
        {
            var jobs = new List<JobRecord>();
            // What another window is downloading is neither taken up nor cleared away.
            if (!Claim()) return jobs;
            try
            {
                disk.Accessing(Root);
                var root = new DirectoryInfo(Root);
                if (!root.Exists || root.LinkTarget != null) return jobs;
                foreach (var entry in root.EnumerateFileSystemInfos().ToList())
                {
                    JobRecord? job = entry is DirectoryInfo { LinkTarget: null }
                        ? Read<JobRecord>(Path.Combine(entry.FullName, JobFileName))
                        : null;
                    if (job != null && job.Number.ToString(CultureInfo.InvariantCulture) == entry.Name && IsWithinBounds(job))
                    {
                        if (job.Importing) RemoveHalfImported(job);
                        jobs.Add(job);
                    }
                    else Delete(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_LEFTOVERS_UNREADABLE: {ex.Message}");
            }
            return jobs.OrderBy(j => j.Order).ToList();
        }

        // A record holds nothing the queue would not have written, so that one that was changed cannot make sums run over.
        private static bool IsWithinBounds(JobRecord job) =>
            job is { Files: { Count: <= MapFetch.MaxFiles } files, Hashes: not null, Title.Length: <= MapJson.MaxTitleChars,
                Artist.Length: <= MapJson.MaxTitleChars, TotalBytes: >= 0 and <= PackageArchive.MaxUnpackedBytes }
            && files.All(f => f != null && MapJson.IsHash(f.Sha256) && f.Bytes is >= 0 and <= PackageArchive.MaxUnpackedBytes);

        public void Delete(long number)
        {
            if (!Claim()) return;
            disk.Accessing(JobFolder(number));
            var folder = new DirectoryInfo(JobFolder(number));
            if (folder.Exists || folder.LinkTarget != null) Delete(folder);
        }

        /// <summary>The map of this number as this game installed it; null before <see cref="LoadInstalled"/>.</summary>
        public InstalledMap? Installed(long number) => installed.GetValueOrDefault(number);

        /// <summary><see cref="Installed"/>, when its file was there at the last look.</summary>
        public InstalledMap? Present(long number) => present.GetValueOrDefault(number);

        /// <summary>Reads the list of installed maps.</summary>
        public void LoadInstalled()
        {
            lock (writing)
            {
                unread = false;
                var read = ReadList();
                // What is known stays when the list cannot be read.
                if (unread) return;
                // Only names of files directly in the chart folder are believed, so that a changed list cannot point elsewhere.
                var records = new Dictionary<long, InstalledMap>();
                foreach (var map in read)
                {
                    if (map?.File is { Length: > 0 } file && Path.GetFileName(file) == file) records[map.Map] = map;
                }
                installed = records;
                CheckFiles();
            }
        }

        /// <summary>
        /// The installed maps whose files were there at the last look. Another object stands for them only once they have
        /// changed. Safe on any thread.
        /// </summary>
        public object PresentRecords => present;

        /// <summary>Looks again which of the installed maps still have their file.</summary>
        public void CheckFiles()
        {
            lock (writing)
            {
                disk.Accessing(chartsDirectory);
                var found = installed.Values.Where(m => File.Exists(PathOf(m))).ToDictionary(m => m.Map);
                var known = present;
                if (found.Count != known.Count || found.Values.Any(m => !known.TryGetValue(m.Map, out var one) || one != m))
                    present = found;
            }
        }

        public void Record(InstalledMap map)
        {
            lock (writing)
            {
                // A late claim reads the list again, so it comes before the map is added.
                bool mayWrite = Claim();
                installed = new Dictionary<long, InstalledMap>(installed) { [map.Map] = map };
                present = new Dictionary<long, InstalledMap>(present) { [map.Map] = map };
                if (unread || !mayWrite) return;
                try
                {
                    disk.Accessing(installedPath);
                    var list = new InstalledList(ListFormat, installed.Values.OrderBy(m => m.Map).ToList());
                    Write(installedPath, JsonConvert.SerializeObject(list, Formatting.Indented));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log($"[WARN] ERR_MAPS_RECORD_UNSAVED: {ex.Message}");
                }
            }
        }

        public string PathOf(InstalledMap map) => Path.Combine(chartsDirectory, map.File);

        /// <summary>Lets another window write.</summary>
        public void Dispose()
        {
            lock (claiming)
            {
                lockFile?.Dispose();
                lockFile = null;
                // Work that outlasted the end of the game writes nothing more.
                closed = true;
            }
        }

        // What Claim's refusal means: another window holds the lock file, or the folder takes no file at all.
        private Exception Refusal()
        {
            lock (claiming)
            {
                return refusal switch
                {
                    UnauthorizedAccessException denied => new UnauthorizedAccessException(denied.Message, denied),
                    // The code of the error stays, by which a full drive is told from a folder that takes no file.
                    IOException failed when !FileLock.IsHeldElsewhere(failed) => new IOException(failed.Message, failed.HResult),
                    _ => new AnotherWindowException()
                };
            }
        }

        // Whether this window writes. The first to hold the lock file does, until it closes. A window that was refused asks
        // again each time, so that one started while another was closing gets its turn.
        private bool Claim()
        {
            lock (claiming)
            {
                if (lockFile != null) return true;
                if (closed) return false;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(installedPath)!);
                    disk.Accessing(Path.ChangeExtension(installedPath, ".lock"));
                    lockFile = new FileStream(Path.ChangeExtension(installedPath, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                        FileShare.None);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (refusal == null) log($"[WARN] ERR_MAPS_LOCK_REFUSED: maps are not downloaded here: {ex.Message}");
                    refusal = ex;
                    return false;
                }
                if (refusal == null) return true;
                refusal = null;
            }
            // What the other window installed meanwhile is not in the list that was read.
            LoadInstalled();
            return true;
        }

        // The entries of the list. A list that is damaged, or of a later form, is copied to .bad before anything can be
        // written in its place; one that cannot be read at all is left alone.
        private List<InstalledMap> ReadList()
        {
            try
            {
                disk.Accessing(installedPath);
                var file = new FileInfo(installedPath);
                if (!file.Exists) return new List<InstalledMap>();
                if (file.Length <= MaxRecordBytes
                    && JsonConvert.DeserializeObject<InstalledList>(File.ReadAllText(installedPath)) is { Format: ListFormat, Maps: { } maps })
                    return maps;
                log($"[WARN] ERR_MAPS_LIST_UNUSABLE: {file.Name} is not a list this version reads");
            }
            catch (JsonException ex)
            {
                log($"[WARN] ERR_MAPS_LIST_UNUSABLE: {Path.GetFileName(installedPath)} is damaged: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_LIST_UNREAD: {Path.GetFileName(installedPath)}: {ex.Message}");
                unread = true;
                return new List<InstalledMap>();
            }
            KeepAside();
            return new List<InstalledMap>();
        }

        private void KeepAside()
        {
            if (!Claim()) return;
            try
            {
                File.Copy(installedPath, installedPath + ".bad", overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_LIST_UNREAD: no copy of the list could be kept: {ex.Message}");
                unread = true;
            }
        }

        /// <summary>Whether the file is as this game wrote it. A file that cannot be read counts as changed.</summary>
        public bool IsUnchanged(InstalledMap map)
        {
            try
            {
                var file = new FileInfo(PathOf(map));
                return file.Exists && file.Length == map.Bytes && HashOf(file.FullName) == map.Sha256;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_FILE_UNREADABLE: {ex.Message}");
                return false;
            }
        }

        public static string HashOf(string path)
        {
            using var stream = SongFiles.OpenShared(path);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        private T? Read<T>(string path) where T : class
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists && file.Length <= MaxRecordBytes ? JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_RECORD_UNREADABLE: {Path.GetFileName(path)}: {ex.Message}");
                return null;
            }
        }

        // Written beside the file and then renamed, so that a game that ends meanwhile leaves the old text or the new one.
        private static void Write(string path, string text)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                FileReplacement.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private void RemoveHalfImported(JobRecord job)
        {
            string stem = MapNames.FileStem(job.Artist, job.Title, job.Number);
            foreach (string file in Directory.EnumerateFiles(chartsDirectory)
                .Where(f => Path.GetFileName(f).StartsWith(stem, StringComparison.Ordinal) && f.EndsWith(".part", StringComparison.Ordinal))
                .ToList())
            {
                Delete(new FileInfo(file));
            }
        }

        // A link is removed as a link: Directory.Delete does not follow one into what it points to.
        private void Delete(FileSystemInfo entry)
        {
            try
            {
                if (entry is DirectoryInfo { LinkTarget: null } folder) folder.Delete(recursive: true);
                else entry.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[WARN] ERR_MAPS_CLEANUP_FAILED: {entry.Name}: {ex.Message}");
            }
        }
    }
}
