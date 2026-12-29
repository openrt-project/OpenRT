using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OpenRT.Startup
{
    /// <summary>What the system knows about a folder and .NET does not say.</summary>
    internal static class RealPath
    {
        /// <summary>
        /// The path of <paramref name="folder"/> as the system knows it, without links and as it is spelled on the disk; its full
        /// path when the system does not say.
        /// </summary>
        public static string Of(string folder)
        {
            string? real = OperatingSystem.IsWindows() ? OnWindows(folder) : OnUnix(folder);
            return real ?? Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        }

        /// <summary>
        /// Whether only this user can do anything in <paramref name="folder"/>. False where it is missing or not given, and on a system
        /// other than Linux.
        /// </summary>
        public static bool IsOursAlone(string? folder)
        {
            const int WriteAndEnter = 3;
            const UnixFileMode Others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
            if (!OperatingSystem.IsLinux() || !Path.IsPathRooted(folder) || !Directory.Exists(folder)) return false;
            try
            {
                // Closed to all but its owner and open to this user: then this user is the owner.
                return (File.GetUnixFileMode(folder) & Others) == 0 && Access(folder, WriteAndEnter) == 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Whether the system gets anywhere from <paramref name="path"/>; .NET says that a broken link exists. Not for Windows.</summary>
        public static bool LeadsSomewhere(string path)
        {
            const int Exists = 0;
            return Access(path, Exists) == 0;
        }

        private static string? OnUnix(string folder)
        {
            IntPtr real = Resolve(folder, IntPtr.Zero);
            if (real == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUTF8(real);
            }
            finally
            {
                Free(real);
            }
        }

        private static string? OnWindows(string folder)
        {
            const uint AskOnly = 0, ShareAll = 7, OpenExisting = 3, AllowFolders = 0x02000000;
            using SafeFileHandle handle = CreateFileW(folder, AskOnly, ShareAll, IntPtr.Zero, OpenExisting, AllowFolders, IntPtr.Zero);
            if (handle.IsInvalid) return null;
            // The longest path Windows has.
            var path = new char[32768];
            uint length = GetFinalPathNameByHandleW(handle, path, (uint)path.Length, 0);
            return length == 0 || length >= path.Length ? null : new string(path, 0, (int)length);
        }

        // With no buffer given, it allocates one that the caller frees.
        [DllImport("libc", EntryPoint = "realpath")]
        private static extern IntPtr Resolve([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr buffer);

        [DllImport("libc", EntryPoint = "free")]
        private static extern void Free(IntPtr memory);

        [DllImport("libc", EntryPoint = "access")]
        private static extern int Access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
    }
}
