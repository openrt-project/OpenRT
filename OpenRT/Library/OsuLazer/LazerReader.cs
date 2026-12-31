using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace OpenRT.Library.OsuLazer
{
    public enum LazerOutcome
    {
        /// <summary>The songs are read, all of one state of the library.</summary>
        Read,

        /// <summary>osu! saved during every try. The library is fine; read it again later.</summary>
        Busy,

        /// <summary>This version of osu! stores its library in a way this game cannot read.</summary>
        OtherLayout,

        /// <summary>The library is damaged, cannot be read, or went away meanwhile; ask <see cref="LazerLocation"/> again.</summary>
        Unreadable
    }

    /// <summary>How one reading of the library ended.</summary>
    /// <param name="Songs">What was found, only with <see cref="LazerOutcome.Read"/>.</param>
    /// <param name="Mark">
    /// The state of the library that was copied, null when there was no copy. After <see cref="LazerOutcome.Read"/> and
    /// <see cref="LazerOutcome.OtherLayout"/>, reading the same state again brings nothing new. After
    /// <see cref="LazerOutcome.Unreadable"/> the cause can be this computer, such as a full drive, so try again, only less often.
    /// </param>
    /// <param name="Problem">What went wrong, for the log; it names no folder and no file. Null after a reading.</param>
    public sealed record LazerReading(LazerOutcome Outcome, LazerSongs? Songs, LazerMark? Mark, string? Problem);

    /// <summary>
    /// Reads the song list of an osu!lazer library without touching it: from a copy, in a process of its own that may crash. It
    /// blocks for up to several seconds, so it belongs on a background thread. Use one reader for each work folder.
    /// </summary>
    public sealed class LazerReader
    {
        // 30,000 sets take two to three seconds.
        private static readonly TimeSpan ReadLimit = TimeSpan.FromMinutes(2);

        // A killed process is gone at once, unless the disk holds it up.
        private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);

        private const string FolderPrefix = "osu-lazer-";
        private const int MaxProblemLength = 200;
        private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

        private readonly SemaphoreSlim reading = new(1, 1);
        private readonly string workFolder;
        private readonly Func<ProcessStartInfo> program;
        private readonly TimeSpan limit;

        /// <param name="workFolder">A folder of the game for the copy, which is there only while the library is read.</param>
        public LazerReader(string workFolder) : this(workFolder, ThisGame, ReadLimit) { }

        /// <param name="program">The program to start, with the arguments before the game's own.</param>
        /// <param name="limit">How long it may run.</param>
        internal LazerReader(string workFolder, Func<ProcessStartInfo> program, TimeSpan limit)
        {
            this.workFolder = Path.GetFullPath(workFolder);
            this.program = program;
            this.limit = limit;
        }

        /// <summary>Run between the tries to copy, instead of a wait, and after each copied block, for tests.</summary>
        internal Action? Pause { get; init; }

        internal Action<long>? Copied { get; init; }

        /// <summary>
        /// Whether the library in <paramref name="folder"/> is another than when it had <paramref name="mark"/>; null when it
        /// cannot be looked at. It reads a few hundred bytes, cheap enough to ask every second.
        /// </summary>
        public static bool? HasChanged(string folder, LazerMark mark)
        {
            try
            {
                return LiveDatabase.Mark(Path.Combine(folder, LazerLocation.DatabaseName)) != mark;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// The songs of the library in <paramref name="folder"/> that <paramref name="known"/> does not hold with the same mark.
        /// </summary>
        /// <param name="known">The ID and <see cref="LazerSet.ComputeMark"/> of every set the caller has; empty gives all.</param>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the reading, or the wait for another one.</exception>
        public LazerReading Read(string folder, IReadOnlyDictionary<Guid, string> known, CancellationToken cancel = default)
        {
            ArgumentNullException.ThrowIfNull(known);
            return ReadOrCount(folder, known, cancel);
        }

        /// <summary>The same without the songs: it only says how many there are.</summary>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the reading, or the wait for another one.</exception>
        public LazerReading Count(string folder, CancellationToken cancel = default) => ReadOrCount(folder, known: null, cancel);

        private LazerReading ReadOrCount(string folder, IReadOnlyDictionary<Guid, string>? known, CancellationToken cancel)
        {
            RemoveLeftovers(cancel);
            string own = Path.Combine(workFolder, FolderPrefix + Guid.NewGuid().ToString("N"));
            LazerMark? mark = null;
            reading.Wait(cancel);
            try
            {
                // The copy holds more of the player than their songs, so other users of the computer cannot open the folder.
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(own);
                else Directory.CreateDirectory(own, OwnerOnly);
                mark = LiveDatabase.Copy(Path.Combine(folder, LazerLocation.DatabaseName), Path.Combine(own, LazerReadCommand.CopyName), cancel, Pause, Copied);
                if (mark == null) return new LazerReading(LazerOutcome.Busy, null, null, "ERR_OSU_LAZER_BUSY: the library was saved during every copy");
                File.WriteAllBytes(Path.Combine(own, LazerReadCommand.KnownName), JsonSerializer.SerializeToUtf8Bytes(known));

                return RunProgram(own, cancel) switch
                {
                    LazerReadCommand.ExitRead => new LazerReading(LazerOutcome.Read, LazerList.Read(Path.Combine(own, LazerReadCommand.ListName)), mark, null),
                    LazerReadCommand.ExitOtherLayout => new LazerReading(LazerOutcome.OtherLayout, null, mark, $"ERR_OSU_LAZER_LAYOUT: {ProblemIn(own)}"),
                    LazerReadCommand.ExitUnreadable => Unreadable(mark, ProblemIn(own)),
                    null => Unreadable(mark, $"the reading process did not end within {limit.TotalSeconds:0.#} seconds"),
                    var code => Unreadable(mark, $"the reading process ended with {code}")
                };
            }
            catch (InvalidDataException ex)
            {
                return Unreadable(mark, ex.Message);
            }
            // The system's own text can name the folder, which holds the player's name.
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception)
            {
                return Unreadable(mark, ex.GetType().Name);
            }
            finally
            {
                Remove(own);
                reading.Release();
            }
        }

        /// <summary>Deletes the copies of a game that ended while it read. Each reading does it first.</summary>
        /// <exception cref="OperationCanceledException"><paramref name="cancel"/> ended the wait for a reading.</exception>
        public void RemoveLeftovers(CancellationToken cancel = default)
        {
            reading.Wait(cancel);
            try
            {
                if (!Directory.Exists(workFolder)) return;
                foreach (string left in Directory.GetDirectories(workFolder, FolderPrefix + "*"))
                    if (Guid.TryParseExact(Path.GetFileName(left)[FolderPrefix.Length..], "N", out _)) Remove(left);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_OSU_LAZER_CLEANUP: old copies cannot be listed: {ex.GetType().Name}");
            }
            finally
            {
                reading.Release();
            }
        }

        private static LazerReading Unreadable(LazerMark? mark, string problem) =>
            new(LazerOutcome.Unreadable, null, mark, $"ERR_OSU_LAZER_UNREADABLE: {problem}");

        /// <summary>Runs the reading process to its end and returns its exit code, or null when it took too long and was ended.</summary>
        private int? RunProgram(string own, CancellationToken cancel)
        {
            ProcessStartInfo start = program();
            start.ArgumentList.Add(LazerReadCommand.Flag);
            start.ArgumentList.Add(own);
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            // The process ends when its input does (LazerReadCommand), and what a crash prints is thrown away.
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;

            using Process process = Process.Start(start) ?? throw new IOException("the reading process did not start");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using CancellationTokenRegistration ending = cancel.Register(() => Kill(process));
            bool ended = process.WaitForExit(limit);
            if (!ended)
            {
                Kill(process);
                process.WaitForExit(EndLimit);
            }
            cancel.ThrowIfCancellationRequested();
            return ended ? process.ExitCode : null;
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
            {
                // It has just ended by itself.
            }
        }

        private static ProcessStartInfo ThisGame()
        {
            string running = Environment.ProcessPath ?? throw new IOException("the game's program is not known");
            var start = new ProcessStartInfo(running);
            // Started as "dotnet OpenRT.dll", the running program is not the game's own.
            if (Path.GetFileNameWithoutExtension(running).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(LazerReader).Assembly.Location);
            return start;
        }

        private static void Remove(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Windows keeps a file that a dying process has open; the next reading tries again.
                Console.WriteLine($"[WARN] ERR_OSU_LAZER_CLEANUP: a copy was not deleted: {ex.GetType().Name}");
            }
        }

        private static string ProblemIn(string own)
        {
            string path = Path.Combine(own, LazerReadCommand.ProblemName);
            if (!File.Exists(path)) return "no reason given";
            string problem = File.ReadAllText(path);
            return problem[..Math.Min(problem.Length, MaxProblemLength)];
        }
    }
}
