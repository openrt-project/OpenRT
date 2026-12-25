using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenRT.Configuration
{
    /// <summary>The outcome of asking the player for a file.</summary>
    /// <param name="Path">The chosen file, or null when the player cancelled or the picker failed.</param>
    /// <param name="Failed">The picker could not be shown or reported an error (already logged with an <c>ERR_FILE_PICKER_*</c> code).</param>
    public sealed record FilePickerResult(string? Path, bool Failed = false);

    /// <summary>
    /// The operating system's file picker: the common Open dialog on Windows; on Linux the desktop's own, through
    /// <c>zenity</c> or <c>kdialog</c> when one is installed. <see cref="Pick"/> blocks until the player answers, so callers
    /// run it off the update and draw threads.
    /// </summary>
    public static class FilePicker
    {
        private static readonly Lazy<string?> LinuxTool = new(FindLinuxTool);

        /// <summary>Whether <see cref="Pick"/> can show a picker here.</summary>
        public static bool IsAvailable => OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && LinuxTool.Value != null);

        /// <summary>
        /// Shows the picker with <paramref name="title"/> and one filter, <paramref name="filterName"/> over <paramref name="patterns"/>
        /// ("*.json"), and returns the chosen file. Never throws: a failure is logged and returned as <see cref="FilePickerResult.Failed"/>.
        /// </summary>
        public static FilePickerResult Pick(string title, string filterName, IReadOnlyList<string> patterns)
        {
            try
            {
                if (OperatingSystem.IsWindows()) return new FilePickerResult(OnDialogThread(() => WindowsOpenDialog.Pick(title, filterName, patterns)));
                if (OperatingSystem.IsLinux() && LinuxTool.Value is { } tool) return LinuxPick(tool, title, filterName, patterns);
                Console.WriteLine("[WARN] ERR_FILE_PICKER_UNAVAILABLE: no file picker on this system");
                return new FilePickerResult(null, Failed: true);
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
            {
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {ex.Message}");
                return new FilePickerResult(null, Failed: true);
            }
        }

        /// <summary>
        /// Shows a folder picker with <paramref name="title"/> and returns the chosen directory path.
        /// Never throws: a failure is logged and returned as <see cref="FilePickerResult.Failed"/>.
        /// </summary>
        public static FilePickerResult PickFolder(string title)
        {
            try
            {
                if (OperatingSystem.IsWindows()) return new FilePickerResult(OnDialogThread(() => WindowsFolderDialog.Pick(title)));
                if (OperatingSystem.IsLinux() && LinuxTool.Value is { } tool) return LinuxPickFolder(tool, title);
                Console.WriteLine("[WARN] ERR_FILE_PICKER_UNAVAILABLE: no folder picker on this system");
                return new FilePickerResult(null, Failed: true);
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
            {
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {ex.Message}");
                return new FilePickerResult(null, Failed: true);
            }
        }

        /// <summary>
        /// Runs <paramref name="show"/> on a thread of its own and returns what it returns or throws. Windows' dialogs need a
        /// single-threaded apartment, which the thread pool does not have: there the folder dialog puts its tree on another
        /// thread, never appears, and takes the game's window down with it.
        /// </summary>
        internal static T OnDialogThread<T>(Func<T> show)
        {
            T result = default!;
            ExceptionDispatchInfo? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    result = show();
                }
                catch (Exception ex)
                {
                    failure = ExceptionDispatchInfo.Capture(ex);
                }
            })
            {
                IsBackground = true,
                Name = "File picker"
            };
            if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            failure?.Throw();
            return result;
        }

        /// <summary>The first of zenity and kdialog found on the search path, or null.</summary>
        private static string? FindLinuxTool()
        {
            string[] directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (string tool in new[] { "zenity", "kdialog" })
            {
                if (directories.Any(d => File.Exists(Path.Combine(d, tool)))) return tool;
            }
            return null;
        }

        private static FilePickerResult LinuxPick(string tool, string title, string filterName, IReadOnlyList<string> patterns)
        {
            var start = new ProcessStartInfo(tool)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            // Arguments are passed one by one, never through a shell, so a title or pattern cannot inject a command.
            if (tool == "zenity")
            {
                start.ArgumentList.Add("--file-selection");
                start.ArgumentList.Add($"--title={title}");
                start.ArgumentList.Add($"--file-filter={filterName} | {string.Join(' ', patterns)}");
            }
            else
            {
                start.ArgumentList.Add("--getopenfilename");
                start.ArgumentList.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                start.ArgumentList.Add($"{string.Join(' ', patterns)}|{filterName}");
                start.ArgumentList.Add("--title");
                start.ArgumentList.Add(title);
            }

            using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} did not start");
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();

            // Both tools exit with 1 when the player cancels.
            if (process.ExitCode == 1) return new FilePickerResult(null);
            if (process.ExitCode != 0)
            {
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {tool} exited with {process.ExitCode}: {error.Trim()}");
                return new FilePickerResult(null, Failed: true);
            }
            string path = output.Trim();
            return new FilePickerResult(path.Length == 0 ? null : path);
        }

        private static FilePickerResult LinuxPickFolder(string tool, string title)
        {
            var start = new ProcessStartInfo(tool)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            // Arguments are passed one by one, never through a shell, so a title cannot inject a command.
            if (tool == "zenity")
            {
                start.ArgumentList.Add("--file-selection");
                start.ArgumentList.Add("--directory");
                start.ArgumentList.Add($"--title={title}");
            }
            else
            {
                start.ArgumentList.Add("--getexistingdirectory");
                start.ArgumentList.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                start.ArgumentList.Add("--title");
                start.ArgumentList.Add(title);
            }

            using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} did not start");
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode == 1) return new FilePickerResult(null);
            if (process.ExitCode != 0)
            {
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {tool} exited with {process.ExitCode}: {error.Trim()}");
                return new FilePickerResult(null, Failed: true);
            }
            string path = output.Trim();
            return new FilePickerResult(path.Length == 0 ? null : path);
        }

        /// <summary>comdlg32's GetOpenFileNameW.</summary>
        private static class WindowsOpenDialog
        {
            private const int MaxPathChars = 4096;
            private const int HideReadOnly = 0x4;
            private const int PathMustExist = 0x800;
            private const int FileMustExist = 0x1000;
            private const int Explorer = 0x80000;
            // Without it the dialog changes the process's working directory, which the game's relative paths depend on.
            private const int NoChangeDir = 0x8;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct OpenFileName
            {
                public int StructSize;
                public IntPtr Owner;
                public IntPtr Instance;
                public IntPtr Filter;
                public IntPtr CustomFilter;
                public int MaxCustomFilter;
                public int FilterIndex;
                public IntPtr File;
                public int MaxFile;
                public IntPtr FileTitle;
                public int MaxFileTitle;
                public IntPtr InitialDir;
                [MarshalAs(UnmanagedType.LPWStr)] public string? Title;
                public int Flags;
                public short FileOffset;
                public short FileExtension;
                public IntPtr DefaultExtension;
                public IntPtr CustomData;
                public IntPtr Hook;
                public IntPtr TemplateName;
                public IntPtr Reserved;
                public int ReservedInt;
                public int FlagsEx;
            }

            [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool GetOpenFileName(ref OpenFileName dialog);

            [DllImport("comdlg32.dll")]
            private static extern int CommDlgExtendedError();

            public static string? Pick(string title, string filterName, IReadOnlyList<string> patterns)
            {
                // The filter is "name\0pattern;pattern\0\0": pairs of strings separated by NUL and ended by an empty one.
                string filter = $"{filterName}\0{string.Join(';', patterns)}\0\0";
                IntPtr filterBuffer = Marshal.StringToHGlobalUni(filter);
                IntPtr fileBuffer = Marshal.AllocHGlobal(MaxPathChars * sizeof(char));
                try
                {
                    Marshal.WriteInt16(fileBuffer, 0);
                    var dialog = new OpenFileName
                    {
                        StructSize = Marshal.SizeOf<OpenFileName>(),
                        Filter = filterBuffer,
                        FilterIndex = 1,
                        File = fileBuffer,
                        MaxFile = MaxPathChars,
                        Title = title,
                        Flags = HideReadOnly | PathMustExist | FileMustExist | Explorer | NoChangeDir
                    };
                    if (GetOpenFileName(ref dialog)) return Marshal.PtrToStringUni(fileBuffer);

                    // Error 0 is the player cancelling.
                    int error = CommDlgExtendedError();
                    if (error != 0) throw new Win32Exception(error, $"the Open dialog failed (comdlg32 error {error})");
                    return null;
                }
                finally
                {
                    Marshal.FreeHGlobal(filterBuffer);
                    Marshal.FreeHGlobal(fileBuffer);
                }
            }
        }

        /// <summary>shell32's SHBrowseForFolderW / SHGetPathFromIDListW.</summary>
        private static class WindowsFolderDialog
        {
            private const uint ReturnOnlyFileSystemDirs = 0x00000001;
            private const uint NewDialogStyle = 0x00000040;
            private const int MaxPathChars = 4096;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct BrowseInfo
            {
                public IntPtr Owner;
                public IntPtr Root;
                public IntPtr DisplayName;
                [MarshalAs(UnmanagedType.LPWStr)] public string? Title;
                public uint Flags;
                public IntPtr Callback;
                public IntPtr LParam;
                public int Image;
            }

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHBrowseForFolderW")]
            private static extern IntPtr SHBrowseForFolder(ref BrowseInfo info);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetPathFromIDListW")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool SHGetPathFromIDList(IntPtr pidl, IntPtr pathBuffer);

            [DllImport("ole32.dll")]
            private static extern void CoTaskMemFree(IntPtr pv);

            public static string? Pick(string title)
            {
                IntPtr pidl = IntPtr.Zero;
                IntPtr pathBuffer = Marshal.AllocHGlobal(MaxPathChars * sizeof(char));
                try
                {
                    Marshal.WriteInt16(pathBuffer, 0);
                    var info = new BrowseInfo
                    {
                        Title = title,
                        Flags = ReturnOnlyFileSystemDirs | NewDialogStyle
                    };
                    pidl = SHBrowseForFolder(ref info);
                    if (pidl == IntPtr.Zero) return null;
                    return SHGetPathFromIDList(pidl, pathBuffer) ? Marshal.PtrToStringUni(pathBuffer) : null;
                }
                finally
                {
                    if (pidl != IntPtr.Zero) CoTaskMemFree(pidl);
                    Marshal.FreeHGlobal(pathBuffer);
                }
            }
        }
    }
}
