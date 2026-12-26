using System;
using System.IO;

namespace OpenRT.MapDownloads
{
    /// <summary>The parts of the file system a download depends on.</summary>
    public interface IDownloadDisk
    {
        /// <summary>The free bytes of the drive that holds <paramref name="folder"/>; null when the system does not say.</summary>
        long? FreeBytes(string folder);

        /// <summary>Opens <paramref name="path"/> to add to its end, and creates it when there is none.</summary>
        Stream Append(string path);

        /// <summary>
        /// Called before the records of the downloads and their folders are read, written or removed at
        /// <paramref name="path"/>. A stand-in takes its time here, as a slow drive would.
        /// </summary>
        void Accessing(string path)
        {
        }
    }

    public sealed class DownloadDisk : IDownloadDisk
    {
        // ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL of Windows, and ENOSPC of Linux and macOS.
        private const int HandleDiskFull = unchecked((int)0x80070027);
        private const int DiskFull = unchecked((int)0x80070070);
        private const int NoSpaceLeft = 28;

        public long? FreeBytes(string folder)
        {
            try
            {
                string full = Path.GetFullPath(folder);
                // A folder that is not made yet lies on the drive of the nearest one that is.
                while (!Directory.Exists(full) && Path.GetDirectoryName(full) is { Length: > 0 } parent) full = parent;
                // Windows takes a drive, not a folder; elsewhere the folder's own drive is the one asked.
                return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : full).AvailableFreeSpace;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // A network share names no drive; a write that finds it full says so.
                return null;
            }
        }

        // Without a buffer, what has arrived is on disk when the game ends, and a full drive shows at the write itself.
        public Stream Append(string path) => new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 1);

        /// <summary>Whether <paramref name="ex"/> says that the drive is full.</summary>
        public static bool IsFull(IOException ex) =>
            ex.HResult is HandleDiskFull or DiskFull || (!OperatingSystem.IsWindows() && ex.HResult == NoSpaceLeft);
    }
}
