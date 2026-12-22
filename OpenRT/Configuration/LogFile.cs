using System;
using System.IO;
using System.Text;

namespace OpenRT.Configuration
{
    /// <summary>
    /// Copies everything written to the console into <c>Logs/openrt.log</c> in the data folder. A Windows release
    /// runs without a console window, so the file is the only place its status lines and errors can be read; the
    /// previous run's log is kept as <c>openrt.previous.log</c> for crash reports.
    /// </summary>
    public static class LogFile
    {
        public const string FileName = "openrt.log";
        public const string PreviousFileName = "openrt.previous.log";

        /// <summary>
        /// Starts copying console output into the log folder under <paramref name="dataRoot"/>. When the file cannot be
        /// opened the console stays as it is and an <c>ERR_LOG_FILE_UNAVAILABLE</c> warning is written; the game runs on.
        /// </summary>
        public static void Start(string dataRoot)
        {
            string folder = Path.Combine(dataRoot, "Logs");
            string path = Path.Combine(folder, FileName);
            try
            {
                Directory.CreateDirectory(folder);
                if (File.Exists(path)) File.Move(path, Path.Combine(folder, PreviousFileName), overwrite: true);
                var file = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
                var tee = new TeeWriter(Console.Out, file);
                openTee = tee;
                Console.SetOut(TextWriter.Synchronized(tee));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_LOG_FILE_UNAVAILABLE: {path}: {ex.Message}");
            }
        }

        // Kept so Stop can release the file; an open log blocks deleting its folder on Windows.
        private static TeeWriter? openTee;

        /// <summary>
        /// Closes the log file, so its folder can be deleted. Console output goes on to the console only, without a warning.
        /// </summary>
        public static void Stop()
        {
            var tee = openTee;
            openTee = null;
            tee?.CloseFile();
        }

        /// <summary>Writes to the original console and the log file; a failing file write never stops console output.</summary>
        private sealed class TeeWriter : TextWriter
        {
            private readonly TextWriter console;
            private TextWriter? file;
            private readonly object fileLock = new();

            public TeeWriter(TextWriter console, TextWriter file)
            {
                this.console = console;
                this.file = file;
            }

            public override Encoding Encoding => console.Encoding;

            public override void Write(char value)
            {
                console.Write(value);
                ToFile(f => f.Write(value));
            }

            public override void Write(string? value)
            {
                console.Write(value);
                ToFile(f => f.Write(value));
            }

            public override void WriteLine(string? value)
            {
                console.WriteLine(value);
                ToFile(f => f.WriteLine(value));
            }

            public override void Flush()
            {
                console.Flush();
                ToFile(f => f.Flush());
            }

            /// <summary>Disposes the log file and writes to the console only from then on.</summary>
            public void CloseFile()
            {
                lock (fileLock)
                {
                    var closing = file;
                    file = null;
                    try
                    {
                        closing?.Dispose();
                    }
                    catch (IOException)
                    {
                        // The file is being abandoned; a failed final flush has nowhere to be reported.
                    }
                }
            }

            private void ToFile(Action<TextWriter> write)
            {
                lock (fileLock)
                {
                    if (file == null) return;
                    try
                    {
                        write(file);
                    }
                    catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                    {
                        // A full disk or a removed drive: keep the game and the console going without the file.
                        file = null;
                        console.WriteLine($"[WARN] ERR_LOG_FILE_WRITE_FAILED: {ex.Message}; logging to the console only");
                    }
                }
            }
        }
    }
}
