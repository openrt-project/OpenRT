using System.Diagnostics;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Tests.OsuLazer
{
    /// <summary>
    /// The programs the tests let a <see cref="LazerReader"/> start: the real game, or this test program in place of it, which
    /// then goes wrong in one way.
    /// </summary>
    internal static class LazerStandIn
    {
        public const string Command = "lazer-stand-in";

        public const string Crashes = "crashes";
        public const string Hangs = "hangs";
        public const string WritesNothing = "writes-nothing";
        public const string CutsTheList = "cuts-the-list";
        public const string WritesTooMuch = "writes-too-much";

        /// <summary>Not a reading process but a game that starts one which hangs, to be killed by the test.</summary>
        private const string Game = "game";

        /// <summary>The number of the process, in the folder it was given.</summary>
        private const string ProcessFile = "process.txt";

        public static ProcessStartInfo TheGame() => Dotnet("OpenRT.dll");

        public static ProcessStartInfo That(string goesWrong) => Dotnet("OpenRT.Tests.dll", Command, goesWrong);

        /// <summary>Starts a game that reads <paramref name="library"/> with a process that never ends by itself.</summary>
        public static Process StartGame(string library, string workFolder)
        {
            ProcessStartInfo start = That(Game);
            start.ArgumentList.Add(library);
            start.ArgumentList.Add(workFolder);
            return Process.Start(start)!;
        }

        /// <summary>Waits for the hanging process that reads below <paramref name="workFolder"/>.</summary>
        public static Process HangingBelow(string workFolder)
        {
            int number = 0;
            HangGuard.Until(() => Directory.Exists(workFolder)
                && Directory.EnumerateFiles(workFolder, ProcessFile, SearchOption.AllDirectories).FirstOrDefault() is { } file
                && int.TryParse(TextOf(file), out number), "the reading process to start");
            return Process.GetProcessById(number);
        }

        public static int Run(string[] args)
        {
            switch (args)
            {
                case [Game, var library, var workFolder]:
                    new LazerReader(workFolder, () => That(Hangs), Timeout.InfiniteTimeSpan).Read(library, new Dictionary<Guid, string>());
                    return 0;
                case [Crashes, ..]:
                    Environment.FailFast("a crash made for a test");
                    return 0;
                case [Hangs, _, var folder]:
                    LazerReadCommand.EndWithTheGame();
                    File.WriteAllText(Path.Combine(folder, "new"), Environment.ProcessId.ToString());
                    File.Move(Path.Combine(folder, "new"), Path.Combine(folder, ProcessFile));
                    Thread.Sleep(Timeout.Infinite);
                    return 0;
                case [WritesNothing, ..]:
                    return LazerReadCommand.ExitRead;
                case [CutsTheList, .. var rest]:
                    return Change(rest, list => list.SetLength(list.Length / 2));
                case [WritesTooMuch, .. var rest]:
                    return Change(rest, list => list.SetLength(LazerList.MaxBytes + 1));
                default:
                    return 64;
            }
        }

        private static int Change(string[] args, Action<FileStream> change)
        {
            int code = LazerReadCommand.Run(args);
            using FileStream list = File.Open(Path.Combine(args[1], LazerReadCommand.ListName), FileMode.Open);
            change(list);
            return code;
        }

        private static string TextOf(string file)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException)
            {
                return "";
            }
        }

        private static ProcessStartInfo Dotnet(string program, params string[] arguments) =>
            new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", [Path.Combine(AppContext.BaseDirectory, program), .. arguments]);
    }
}
