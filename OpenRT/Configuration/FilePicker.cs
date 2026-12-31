using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace OpenRT.Configuration
{
    /// <summary>The outcome of asking the player for a file or folder.</summary>
    /// <param name="Path">The chosen path, or null when the player cancelled or the picker failed.</param>
    /// <param name="Failed">The picker could not be shown or reported an error (already logged with an <c>ERR_FILE_PICKER_*</c> code).</param>
    /// <param name="ErrorMessage">Internal diagnostic detail when <paramref name="Failed"/> is true; never shown to the player.</param>
    public sealed record FilePickerResult(string? Path, bool Failed = false, string? ErrorMessage = null)
    {
        /// <summary>The player dismissed the picker without choosing a path.</summary>
        public static readonly FilePickerResult Canceled = new(null, Failed: false);

        /// <summary>The player chose <paramref name="path"/>.</summary>
        public static FilePickerResult Picked(string path) => new(path, Failed: false);

        /// <summary>The picker could not be shown or returned an error.</summary>
        public static FilePickerResult Error(string message) => new(null, Failed: true, ErrorMessage: message);
    }

    internal static class WindowsDialogHResults
    {
        public const int SOk = 0x00000000;
        public const int SFalse = 0x00000001;
        public const int RpcEChangedMode = unchecked((int)0x80010106);
        public const int ErrorCancelled = unchecked((int)0x800704C7);
    }

    internal enum WindowsDialogShowOutcome
    {
        Succeeded,
        Canceled,
        Failed
    }

    internal enum WindowsOleInitOutcome
    {
        Initialized,
        ChangedMode,
        Failed
    }

    internal sealed record WindowsFolderDialogAttempt(bool Instantiated, FilePickerResult? Result, int InstantiationHResult = 0);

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
        public static FilePickerResult Pick(string title, string filterName, IReadOnlyList<string> patterns, IntPtr ownerWindow = default)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var result = OnDialogThread(() => WindowsOpenDialog.Pick(title, filterName, patterns, ownerWindow));
                    if (result.Failed)
                        Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {result.ErrorMessage ?? "the Open dialog failed"}");
                    return result;
                }
                if (OperatingSystem.IsLinux() && LinuxTool.Value is { } tool) return LinuxPick(tool, title, filterName, patterns);
                Console.WriteLine("[WARN] ERR_FILE_PICKER_UNAVAILABLE: no file picker on this system");
                return FilePickerResult.Error("no file picker on this system");
            }
            catch (Exception ex) when (ex is Win32Exception or COMException or IOException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
            {
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {ex.Message}");
                return FilePickerResult.Error(ex.Message);
            }
        }

        /// <summary>
        /// Shows a folder picker with <paramref name="title"/> and returns the chosen directory path.
        /// Never throws: a failure is logged and returned as <see cref="FilePickerResult.Failed"/>.
        /// </summary>
        public static FilePickerResult PickFolder(string title, IntPtr ownerWindow = default, string? initialDirectory = null)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var result = OnDialogThread(() => WindowsFolderDialog.Pick(title, ownerWindow, initialDirectory));
                    if (result.Failed)
                        Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {result.ErrorMessage ?? "the Folder dialog failed"}");
                    return result;
                }
                if (OperatingSystem.IsLinux() && LinuxTool.Value is { } tool) return LinuxPickFolder(tool, title, initialDirectory);
                Console.WriteLine("[WARN] ERR_FILE_PICKER_UNAVAILABLE: no folder picker on this system");
                return FilePickerResult.Error("no folder picker on this system");
            }
            catch (Exception ex) when (ex is Win32Exception or COMException or IOException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
            {
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {ex.Message}");
                return FilePickerResult.Error(ex.Message);
            }
        }

        /// <summary>Classifies an <c>IModalWindow.Show</c> HRESULT into success, cancellation, or error.</summary>
        internal static WindowsDialogShowOutcome ClassifyShowHResult(int hresult)
        {
            if (hresult >= 0) return WindowsDialogShowOutcome.Succeeded;
            if (hresult == WindowsDialogHResults.ErrorCancelled) return WindowsDialogShowOutcome.Canceled;
            return WindowsDialogShowOutcome.Failed;
        }

        /// <summary>Classifies an <c>OleInitialize</c> HRESULT to decide whether <c>OleUninitialize</c> must balance it.</summary>
        internal static WindowsOleInitOutcome ClassifyOleInitHResult(int hresult) => hresult switch
        {
            WindowsDialogHResults.SOk or WindowsDialogHResults.SFalse => WindowsOleInitOutcome.Initialized,
            WindowsDialogHResults.RpcEChangedMode => WindowsOleInitOutcome.ChangedMode,
            _ => WindowsOleInitOutcome.Failed
        };

        /// <summary>
        /// Initializes OLE around <paramref name="action"/> and balances <c>S_OK</c> / <c>S_FALSE</c> with
        /// <paramref name="oleUninitialize"/> in <c>finally</c>. <c>RPC_E_CHANGED_MODE</c> proceeds without uninitializing;
        /// any other error throws <see cref="COMException"/> without invoking <paramref name="action"/>.
        /// </summary>
        internal static T RunWithOle<T>(Func<int> oleInitialize, Action oleUninitialize, Func<WindowsOleInitOutcome, T> action)
        {
            int hr = oleInitialize();
            var outcome = ClassifyOleInitHResult(hr);
            if (outcome == WindowsOleInitOutcome.Failed)
                throw new COMException($"OleInitialize failed (0x{hr:X8})", hr);

            bool shouldUninitialize = outcome == WindowsOleInitOutcome.Initialized;
            try
            {
                return action(outcome);
            }
            finally
            {
                if (shouldUninitialize) oleUninitialize();
            }
        }

        /// <summary>
        /// Runs the modern <c>IFileOpenDialog</c> attempt first and falls back to <c>SHBrowseForFolderW</c> only when
        /// <c>IFileOpenDialog</c> could not be instantiated.
        /// </summary>
        internal static FilePickerResult PickWindowsFolderWithFallback(
            Func<WindowsFolderDialogAttempt> tryModernDialog,
            Func<FilePickerResult> fallbackBrowseDialog)
        {
            var modern = tryModernDialog();
            if (modern.Instantiated)
                return modern.Result ?? FilePickerResult.Error("the Folder dialog returned no result");

            Console.WriteLine($"[WARN] ERR_FILE_PICKER_FALLBACK: IFileOpenDialog unavailable (0x{modern.InstantiationHResult:X8}); falling back to SHBrowseForFolderW");
            return fallbackBrowseDialog();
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
            if (process.ExitCode == 1) return FilePickerResult.Canceled;
            if (process.ExitCode != 0)
            {
                string message = $"{tool} exited with {process.ExitCode}: {error.Trim()}";
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {message}");
                return FilePickerResult.Error(message);
            }
            string path = output.Trim();
            return path.Length == 0 ? FilePickerResult.Canceled : FilePickerResult.Picked(path);
        }

        private static FilePickerResult LinuxPickFolder(string tool, string title, string? initialDirectory)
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
                if (!string.IsNullOrWhiteSpace(initialDirectory))
                    start.ArgumentList.Add($"--filename={initialDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)}{Path.DirectorySeparatorChar}");
            }
            else
            {
                start.ArgumentList.Add("--getexistingdirectory");
                start.ArgumentList.Add(!string.IsNullOrWhiteSpace(initialDirectory)
                    ? initialDirectory
                    : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
                start.ArgumentList.Add("--title");
                start.ArgumentList.Add(title);
            }

            using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} did not start");
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode == 1) return FilePickerResult.Canceled;
            if (process.ExitCode != 0)
            {
                string message = $"{tool} exited with {process.ExitCode}: {error.Trim()}";
                Console.WriteLine($"[ERROR] ERR_FILE_PICKER_FAILED: {message}");
                return FilePickerResult.Error(message);
            }
            string path = output.Trim();
            return path.Length == 0 ? FilePickerResult.Canceled : FilePickerResult.Picked(path);
        }

        /// <summary>ole32 apartment initialization and COM task memory release.</summary>
        [SupportedOSPlatform("windows")]
        private static class WindowsOle
        {
            [DllImport("ole32.dll")]
            public static extern int OleInitialize(IntPtr reserved);

            [DllImport("ole32.dll")]
            public static extern void OleUninitialize();

            [DllImport("ole32.dll")]
            public static extern void CoTaskMemFree(IntPtr pv);
        }

        /// <summary>comdlg32's GetOpenFileNameW.</summary>
        [SupportedOSPlatform("windows")]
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

            public static FilePickerResult Pick(string title, string filterName, IReadOnlyList<string> patterns, IntPtr ownerWindow) =>
                RunWithOle(
                    () => WindowsOle.OleInitialize(IntPtr.Zero),
                    WindowsOle.OleUninitialize,
                    _ => PickCore(title, filterName, patterns, ownerWindow));

            private static FilePickerResult PickCore(string title, string filterName, IReadOnlyList<string> patterns, IntPtr ownerWindow)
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
                        Owner = ownerWindow,
                        Filter = filterBuffer,
                        FilterIndex = 1,
                        File = fileBuffer,
                        MaxFile = MaxPathChars,
                        Title = title,
                        Flags = HideReadOnly | PathMustExist | FileMustExist | Explorer | NoChangeDir
                    };
                    if (GetOpenFileName(ref dialog))
                    {
                        string? path = Marshal.PtrToStringUni(fileBuffer);
                        return string.IsNullOrWhiteSpace(path)
                            ? FilePickerResult.Error("GetOpenFileNameW returned an empty file path")
                            : FilePickerResult.Picked(path);
                    }

                    // Error 0 is the player cancelling.
                    int error = CommDlgExtendedError();
                    if (error != 0) throw new Win32Exception(error, $"the Open dialog failed (comdlg32 error {error})");
                    return FilePickerResult.Canceled;
                }
                finally
                {
                    Marshal.FreeHGlobal(filterBuffer);
                    Marshal.FreeHGlobal(fileBuffer);
                }
            }
        }

        /// <summary>Modern Windows COM IFileOpenDialog with SHBrowseForFolderW fallback, both under an OLE-initialized STA thread.</summary>
        [SupportedOSPlatform("windows")]
        private static class WindowsFolderDialog
        {
            private const uint ClsCtxInprocServer = 0x1;

            // FILEOPENDIALOGOPTIONS
            private const uint FosNoChangeDir = 0x00000008;
            private const uint FosPickFolders = 0x00000020;
            private const uint FosForceFileSystem = 0x00000040;
            private const uint FosPathMustExist = 0x00000800;

            // SIGDN_FILESYSPATH
            private const uint SigdnFileSysPath = 0x80058000;

            // SHBrowseForFolderW flags (BIF_*)
            private const uint ReturnOnlyFileSystemDirs = 0x00000001;
            private const uint NewDialogStyle = 0x00000040;
            private const int MaxPathChars = 4096;
            private const int BrowseDisplayNameChars = 260;

            private static readonly Guid ClsidFileOpenDialog = new("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
            private static readonly Guid IidFileOpenDialog = new("d57c7288-d4ad-4768-be02-9d969532d960");
            private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

            [ComImport]
            [Guid("d57c7288-d4ad-4768-be02-9d969532d960")]
            [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            private interface IFileOpenDialog
            {
                // IModalWindow
                [PreserveSig] int Show(IntPtr hwndOwner);

                // IFileDialog
                [PreserveSig] int SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
                [PreserveSig] int SetFileTypeIndex(uint iFileType);
                [PreserveSig] int GetFileTypeIndex(out uint piFileType);
                [PreserveSig] int Advise(IntPtr pfde, out uint pdwCookie);
                [PreserveSig] int Unadvise(uint dwCookie);
                [PreserveSig] int SetOptions(uint fos);
                [PreserveSig] int GetOptions(out uint pfos);
                [PreserveSig] int SetDefaultFolder(IShellItem psi);
                [PreserveSig] int SetFolder(IShellItem psi);
                [PreserveSig] int GetFolder(out IShellItem? ppsi);
                [PreserveSig] int GetCurrentSelection(out IShellItem? ppsi);
                [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
                [PreserveSig] int GetFileName(out IntPtr pszName);
                [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
                [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
                [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
                [PreserveSig] int GetResult(out IShellItem? ppsi);
                [PreserveSig] int AddPlace(IShellItem psi, int fdap);
                [PreserveSig] int SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
                [PreserveSig] int Close(int hr);
                [PreserveSig] int SetClientGuid(ref Guid guid);
                [PreserveSig] int ClearClientData();
                [PreserveSig] int SetFilter(IntPtr pFilter);

                // IFileOpenDialog
                [PreserveSig] int GetResults(out IntPtr ppenum);
                [PreserveSig] int GetSelectedItems(out IntPtr ppsai);
            }

            [ComImport]
            [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
            [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            private interface IShellItem
            {
                [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
                [PreserveSig] int GetParent(out IShellItem? ppsi);
                [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
                [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
                [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
            }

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

            [DllImport("ole32.dll")]
            private static extern int CoCreateInstance(
                ref Guid rclsid,
                IntPtr pUnkOuter,
                uint dwClsContext,
                ref Guid riid,
                out IntPtr ppv);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
            private static extern int SHCreateItemFromParsingName(
                string pszPath,
                IntPtr pbc,
                ref Guid riid,
                out IntPtr ppv);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHBrowseForFolderW")]
            private static extern IntPtr SHBrowseForFolder(ref BrowseInfo info);

            [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetPathFromIDListW")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool SHGetPathFromIDList(IntPtr pidl, IntPtr pathBuffer);

            public static FilePickerResult Pick(string title, IntPtr ownerWindow, string? initialDirectory) =>
                RunWithOle(
                    () => WindowsOle.OleInitialize(IntPtr.Zero),
                    WindowsOle.OleUninitialize,
                    oleOutcome => PickWindowsFolderWithFallback(
                        () => TryPickWithFileOpenDialog(title, ownerWindow, initialDirectory),
                        () => PickWithBrowseForFolder(title, ownerWindow, oleOutcome)));

            private static WindowsFolderDialogAttempt TryPickWithFileOpenDialog(string title, IntPtr ownerWindow, string? initialDirectory)
            {
                Guid clsid = ClsidFileOpenDialog;
                Guid iid = IidFileOpenDialog;
                IntPtr rawDialog = IntPtr.Zero;
                IFileOpenDialog? dialog = null;
                IShellItem? initialItem = null;
                IShellItem? resultItem = null;
                IntPtr pathPtr = IntPtr.Zero;
                try
                {
                    int createHr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxInprocServer, ref iid, out rawDialog);
                    if (createHr < 0 || rawDialog == IntPtr.Zero)
                        return new WindowsFolderDialogAttempt(Instantiated: false, Result: null, InstantiationHResult: createHr);

                    dialog = (IFileOpenDialog)Marshal.GetObjectForIUnknown(rawDialog);
                    Marshal.Release(rawDialog);
                    rawDialog = IntPtr.Zero;

                    int optionsHr = dialog.GetOptions(out uint options);
                    if (optionsHr < 0)
                        return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error($"IFileOpenDialog.GetOptions failed (0x{optionsHr:X8})"));

                    int setOptionsHr = dialog.SetOptions(options | FosPickFolders | FosForceFileSystem | FosNoChangeDir | FosPathMustExist);
                    if (setOptionsHr < 0)
                        return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error($"IFileOpenDialog.SetOptions failed (0x{setOptionsHr:X8})"));

                    if (!string.IsNullOrEmpty(title))
                    {
                        int titleHr = dialog.SetTitle(title);
                        if (titleHr < 0)
                            return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error($"IFileOpenDialog.SetTitle failed (0x{titleHr:X8})"));
                    }

                    if (!string.IsNullOrWhiteSpace(initialDirectory))
                    {
                        Guid shellItemIid = IidShellItem;
                        int itemHr = SHCreateItemFromParsingName(initialDirectory, IntPtr.Zero, ref shellItemIid, out IntPtr rawInitial);
                        if (itemHr >= 0 && rawInitial != IntPtr.Zero)
                        {
                            try
                            {
                                initialItem = (IShellItem)Marshal.GetObjectForIUnknown(rawInitial);
                            }
                            finally
                            {
                                Marshal.Release(rawInitial);
                            }
                            int folderHr = dialog.SetFolder(initialItem);
                            if (folderHr < 0)
                                Console.WriteLine($"[WARN] ERR_FILE_PICKER_INITIAL_DIR: IFileOpenDialog.SetFolder failed (0x{folderHr:X8})");
                        }
                    }

                    int showHr = dialog.Show(ownerWindow);
                    switch (ClassifyShowHResult(showHr))
                    {
                        case WindowsDialogShowOutcome.Canceled:
                            return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Canceled);
                        case WindowsDialogShowOutcome.Failed:
                            return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error($"IFileOpenDialog.Show failed (0x{showHr:X8})"));
                    }

                    int resultHr = dialog.GetResult(out resultItem);
                    if (resultHr < 0 || resultItem == null)
                        return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error($"IFileOpenDialog.GetResult failed (0x{resultHr:X8})"));

                    int nameHr = resultItem.GetDisplayName(SigdnFileSysPath, out pathPtr);
                    if (nameHr < 0 || pathPtr == IntPtr.Zero)
                        return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error($"IShellItem.GetDisplayName failed (0x{nameHr:X8})"));

                    string? path = Marshal.PtrToStringUni(pathPtr);
                    if (string.IsNullOrWhiteSpace(path))
                        return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Error("IFileOpenDialog returned an empty folder path"));

                    return new WindowsFolderDialogAttempt(Instantiated: true, Result: FilePickerResult.Picked(path));
                }
                finally
                {
                    if (pathPtr != IntPtr.Zero) WindowsOle.CoTaskMemFree(pathPtr);
                    if (resultItem != null) Marshal.ReleaseComObject(resultItem);
                    if (initialItem != null) Marshal.ReleaseComObject(initialItem);
                    if (dialog != null) Marshal.ReleaseComObject(dialog);
                    if (rawDialog != IntPtr.Zero) Marshal.Release(rawDialog);
                }
            }

            private static FilePickerResult PickWithBrowseForFolder(string title, IntPtr ownerWindow, WindowsOleInitOutcome oleOutcome)
            {
                IntPtr pidl = IntPtr.Zero;
                IntPtr displayNameBuffer = Marshal.AllocHGlobal(BrowseDisplayNameChars * sizeof(char));
                IntPtr pathBuffer = Marshal.AllocHGlobal(MaxPathChars * sizeof(char));
                try
                {
                    Marshal.WriteInt16(displayNameBuffer, 0);
                    Marshal.WriteInt16(pathBuffer, 0);
                    // BIF_NEWDIALOGSTYLE requires an STA thread initialized with OleInitialize.
                    uint flags = oleOutcome == WindowsOleInitOutcome.Initialized
                        ? ReturnOnlyFileSystemDirs | NewDialogStyle
                        : ReturnOnlyFileSystemDirs;
                    var info = new BrowseInfo
                    {
                        Owner = ownerWindow,
                        DisplayName = displayNameBuffer,
                        Title = title,
                        Flags = flags
                    };
                    pidl = SHBrowseForFolder(ref info);
                    if (pidl == IntPtr.Zero) return FilePickerResult.Canceled;
                    if (!SHGetPathFromIDList(pidl, pathBuffer))
                        return FilePickerResult.Error("SHGetPathFromIDListW could not resolve the chosen folder");
                    string? path = Marshal.PtrToStringUni(pathBuffer);
                    return string.IsNullOrWhiteSpace(path)
                        ? FilePickerResult.Error("SHGetPathFromIDListW returned an empty folder path")
                        : FilePickerResult.Picked(path);
                }
                finally
                {
                    if (pidl != IntPtr.Zero) WindowsOle.CoTaskMemFree(pidl);
                    Marshal.FreeHGlobal(displayNameBuffer);
                    Marshal.FreeHGlobal(pathBuffer);
                }
            }
        }
    }
}
