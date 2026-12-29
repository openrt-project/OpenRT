using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// The second process in which the game reads its copy of osu!'s database, because a damaged one can end the whole process.
    /// <see cref="LazerReader"/> starts the game's own program with <see cref="Flag"/> and a folder that holds the copy; players
    /// never do. It opens no window, sound, settings or database of the game, writes the list into the same folder and ends.
    /// </summary>
    internal static class LazerReadCommand
    {
        public const string Flag = "--read-osu-lazer-copy";

        // Not the name osu! uses, so that a folder of osu! given by mistake is refused instead of opened.
        public const string CopyName = "copy.realm";
        public const string KnownName = "known.json";
        public const string ListName = "list.jsonl";
        public const string ProblemName = "problem.txt";

        public const int ExitRead = 0;
        public const int ExitUsage = 64;

        // Windows ends an aborted process with 3, and Linux a killed one with 128 and more, so these stay clear of both.
        public const int ExitOtherLayout = 70;
        public const int ExitUnreadable = 71;

        public static bool IsCommand(string[] args) => args.Length > 0 && args[0] == Flag;

        public static int Run(string[] args)
        {
            if (args.Length != 2 || !Path.IsPathFullyQualified(args[1]) || !File.Exists(Path.Combine(args[1], CopyName))) return ExitUsage;
            string folder = args[1];
            EndWithTheGame();
            if (OperatingSystem.IsWindows()) SetErrorMode(NoErrorWindows);
            try
            {
                var known = JsonSerializer.Deserialize<Dictionary<Guid, string>>(File.ReadAllBytes(Path.Combine(folder, KnownName))) ?? [];
                using var list = new LazerList.Writer(Path.Combine(folder, ListName));
                RealmSongs.Write(Path.Combine(folder, CopyName), known, list);
                return ExitRead;
            }
            // A damaged database makes the package throw anything. Its own texts can name folders, so only the kind is told.
            catch (Exception ex)
            {
                return Fail(folder, ex is UnknownLayoutException ? ExitOtherLayout : ExitUnreadable,
                    ex is UnknownLayoutException || ex is InvalidDataException ? ex.Message : ex.GetType().Name);
            }
        }

        private static int Fail(string folder, int code, string problem)
        {
            try
            {
                File.WriteAllText(Path.Combine(folder, ProblemName), problem);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The code alone says enough.
            }
            return code;
        }

        // The game holds the other end of the input and never writes to it, so the input ends when the game does, however it ends.
        internal static void EndWithTheGame() => new Thread(() =>
        {
            try
            {
                using Stream input = Console.OpenStandardInput();
                while (input.ReadByte() >= 0)
                {
                }
            }
            catch (IOException)
            {
            }
            // An orderly end would wait for the database package.
            Process.GetCurrentProcess().Kill();
        })
        { IsBackground = true, Name = "End with the game" }.Start();

        // Without these Windows can show a window about the crash of a process the player knows nothing of.
        private const uint NoErrorWindows = 0x0001 | 0x0002;

        [DllImport("kernel32.dll")]
        private static extern uint SetErrorMode(uint mode);
    }
}
