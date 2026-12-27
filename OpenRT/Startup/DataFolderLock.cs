using System;
using System.IO;
using OpenRT.Storage;

namespace OpenRT.Startup
{
    internal enum LockResult
    {
        /// <summary>This start holds the folder until <see cref="DataFolderLock.Dispose"/> or the end of its process.</summary>
        Taken,

        /// <summary>A running game holds the folder.</summary>
        Held,

        /// <summary>The folder takes no lock, so nobody can tell whether a game runs in it.</summary>
        Unavailable
    }

    /// <summary>
    /// The right to be the one running game of a data folder.
    /// </summary>
    // It is an open file in the folder and not a named mutex or pipe. The system takes the lock back at the end of the process,
    // however it ends, so what stays on the disk says nothing and never has to be cleaned up. And the system decides which file it
    // is, so every way to the folder (a link, a network drive, another spelling) leads to the same lock, where a name would first
    // have to be worked out from the path.
    internal sealed class DataFolderLock : IDisposable
    {
        public const string FileName = "openrt.lock";

        // On Linux and Macs whoever may read a file may also lock it, so other users of the computer may not.
        private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        private readonly string path;
        private readonly Func<string, FileStream> open;
        private FileStream? held;

        /// <param name="open">Opens the file so that nobody else can; stands for a file system without locks in tests.</param>
        public DataFolderLock(string dataFolder, Func<string, FileStream>? open = null)
        {
            path = Path.Combine(dataFolder, FileName);
            this.open = open ?? OpenAlone;
        }

        /// <summary>Why the last <see cref="TryTake"/> answered <see cref="LockResult.Unavailable"/>, for the log.</summary>
        public string? Problem { get; private set; }

        public LockResult TryTake()
        {
            if (held != null) return LockResult.Taken;
            FileStream? file = null;
            try
            {
                file = open(path);
                if (!IsRefusedNow())
                {
                    file.Dispose();
                    Problem = $"{path}: the file system keeps no locks";
                    return LockResult.Unavailable;
                }
                held = file;
                CloseToOthers(file);
                return LockResult.Taken;
            }
            catch (IOException ex) when (FileLock.IsHeldElsewhere(ex))
            {
                return LockResult.Held;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                file?.Dispose();
                Problem = $"{path}: {ex.Message}";
                return LockResult.Unavailable;
            }
        }

        // Some file systems take no locks, and .NET then opens the file without one and says nothing. Only asking for it a second
        // time shows whether the lock holds.
        private bool IsRefusedNow()
        {
            try
            {
                open(path).Dispose();
                return false;
            }
            catch (IOException ex) when (FileLock.IsHeldElsewhere(ex))
            {
                return true;
            }
        }

        // A file that is there already, such as one from a copied folder, keeps the rights it has. Where they cannot be changed, the
        // lock holds all the same.
        private static void CloseToOthers(FileStream file)
        {
            if (OperatingSystem.IsWindows()) return;
            try
            {
                File.SetUnixFileMode(file.SafeFileHandle, OwnerOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        // The file stays when the game ends: a start that opened it just before it was deleted would hold a file that no later start
        // can find.
        private static FileStream OpenAlone(string path)
        {
            var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerOnly;
            return new FileStream(path, options);
        }

        public void Dispose()
        {
            held?.Dispose();
            held = null;
        }
    }
}
