using System;
using System.IO;

namespace OpenRT.Storage
{
    /// <summary>What the systems answer about a file that another holder opened for itself (<see cref="FileShare.None"/>).</summary>
    internal static class FileLock
    {
        /// <summary>Whether a file was refused because somebody else holds it, and not for a reason of its own.</summary>
        // ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION of Windows, and EWOULDBLOCK of Linux and of macOS.
        public static bool IsHeldElsewhere(IOException ex) => ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
            || (!OperatingSystem.IsWindows() && ex.HResult is 11 or 35);
    }
}
