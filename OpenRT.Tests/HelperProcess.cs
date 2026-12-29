using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Startup;

namespace OpenRT.Tests
{
    /// <summary>
    /// Another process, for what only shows between two of them. <see cref="Main"/> runs in it, and the test talks to it line by
    /// line. Disposing kills it.
    /// </summary>
    internal sealed class HelperProcess : IDisposable
    {
        private const string HoldCommand = "hold-data-folder";

        private readonly Process process;
        private readonly Task<string> errors;

        private HelperProcess(Process process)
        {
            this.process = process;
            errors = process.StandardError.ReadToEndAsync();
        }

        /// <summary>
        /// Starts a process that says "ready", waits for a line, then takes <paramref name="dataFolder"/> like a game that starts,
        /// says how that went (<see cref="StartResult"/>), and keeps the folder until it gets another line or its input ends.
        /// </summary>
        public static HelperProcess ToHold(string dataFolder) => new(Start("OpenRT.Tests.dll", HoldCommand, dataFolder));

        /// <summary>Starts the game itself with <paramref name="dataFolder"/>.</summary>
        public static HelperProcess Game(string dataFolder) => new(Start("OpenRT.dll", dataFolder: dataFolder));

        private static Process Start(string program, string? command = null, string dataFolder = "")
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                ArgumentList = { Path.Combine(AppContext.BaseDirectory, program) },
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            if (command != null)
            {
                start.ArgumentList.Add(command);
                start.ArgumentList.Add(dataFolder);
            }
            start.Environment["OPENRT_DATA_DIR"] = dataFolder;
            return Process.Start(start)!;
        }

        /// <summary>The next line the process writes; null once it has ended.</summary>
        public string? ReadLine()
        {
            var line = process.StandardOutput.ReadLineAsync();
            HangGuard.Wait("a line of the other process", line);
            return line.Result;
        }

        /// <summary>Everything the process writes until it ends.</summary>
        public (int ExitCode, string Output) ReadToEnd()
        {
            var output = process.StandardOutput.ReadToEndAsync();
            HangGuard.Wait("the other process to end", output, errors, process.WaitForExitAsync());
            return (process.ExitCode, output.Result + errors.Result);
        }

        public void WriteLine() => process.StandardInput.WriteLine();

        /// <summary>Ends the process as a crash or the system would, with no chance to clean up.</summary>
        public void Kill()
        {
            process.Kill();
            HangGuard.Wait("the killed process to end", process.WaitForExitAsync());
        }

        public void Dispose()
        {
            if (!process.HasExited) Kill();
            process.Dispose();
        }

        private static int Main(string[] args)
        {
            if (args is [OsuLazer.LazerStandIn.Command, ..]) return OsuLazer.LazerStandIn.Run(args[1..]);
            if (args is not [HoldCommand, var dataFolder]) return 64;

            Console.WriteLine("ready");
            Console.ReadLine();
            var problems = new List<string>();
            var requests = new ShowRequests();
            // Stands for the loop of the game's window.
            new Thread(() =>
            {
                while (true)
                {
                    requests.Take(() => { });
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true }.Start();
            using var game = OnlyGame.Enter(dataFolder, requests, problems.Add);
            Console.WriteLine(problems.Count == 0 ? game.Result : string.Join(" ", problems));
            Console.ReadLine();
            return 0;
        }
    }
}
