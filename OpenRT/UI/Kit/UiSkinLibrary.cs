using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The UI skins of one folder, reloaded when a skin file is saved, so a skin can be edited while the
    /// game shows it. Readers on any thread get a complete set: a reload builds a new set and swaps it in.
    /// </summary>
    public sealed class UiSkinLibrary : IDisposable
    {
        private const int ReloadDelayMs = 150;

        private readonly FileSystemWatcher? watcher;
        private readonly Timer reloadTimer;
        private IReadOnlyDictionary<string, UiSkin> skins = new Dictionary<string, UiSkin>();
        private IReadOnlyList<string> problems = Array.Empty<string>();
        private int version;

        public string Directory { get; }

        /// <summary>The current skins by name; always includes the default.</summary>
        public IReadOnlyDictionary<string, UiSkin> Skins => Volatile.Read(ref skins);

        /// <summary>What the last reload reported (unreadable files, bad values, broken "extends").</summary>
        public IReadOnlyList<string> Problems => Volatile.Read(ref problems);

        /// <summary>Increases with every reload, so a screen can notice new skins.</summary>
        public int Version => Volatile.Read(ref version);

        public DateTime LastReload { get; private set; }

        public UiSkinLibrary(string directory, bool watch)
        {
            Directory = directory;
            reloadTimer = new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
            Reload();

            if (!watch || !System.IO.Directory.Exists(directory)) return;
            watcher = new FileSystemWatcher(directory, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            // Editors save in bursts (write, rename, touch); one reload after the burst settles.
            FileSystemEventHandler schedule = (_, _) => reloadTimer.Change(ReloadDelayMs, Timeout.Infinite);
            watcher.Changed += schedule;
            watcher.Created += schedule;
            watcher.Deleted += schedule;
            watcher.Renamed += (_, _) => reloadTimer.Change(ReloadDelayMs, Timeout.Infinite);
        }

        /// <summary>
        /// The folder to edit skins in: the source tree's skins when running from a checkout (so edits to
        /// the repository files show at once), otherwise the copy next to the executable.
        /// </summary>
        public static string FindDirectory(string dataRoot)
        {
            string source = Path.Combine(dataRoot, "OpenRT", "Resources", "UiSkins");
            return System.IO.Directory.Exists(source) ? source : UiSkinLoader.DefaultDirectory;
        }

        public void Reload()
        {
            var reports = new List<string>();
            var loaded = UiSkinLoader.LoadAll(Directory, reports.Add);
            Volatile.Write(ref problems, reports);
            Volatile.Write(ref skins, loaded);
            LastReload = DateTime.Now;
            Interlocked.Increment(ref version);
        }

        public void Dispose()
        {
            watcher?.Dispose();
            reloadTimer.Dispose();
        }
    }
}
