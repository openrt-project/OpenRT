using System.Globalization;
using System.Reflection;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Judge.CaseMaking;
using OpenRT.Judge.Judging;
using OpenRT.Storage;

namespace OpenRT.Judge
{
    /// <summary>The command line (README.md). Results go to the standard output, everything else to the error output.</summary>
    internal static class Program
    {
        private const string Usage =
            "[ERROR] ERR_JUDGE_USAGE: OpenRT.Judge judge [--workers N] < jobs.jsonl > results.jsonl\n" +
            "                          OpenRT.Judge cases <seed> <count> <folder>";

        private const int MostWorkers = 64;

        private static async Task<int> Main(string[] args)
        {
            Stream output = Console.OpenStandardOutput();
            // The game's classes write their warnings to the console, which here holds results and nothing else.
            Console.SetOut(Console.Error);
            Action<string> log = Console.Error.WriteLine;

            if (args.Length >= 1 && args[0] == "judge")
            {
                int workers = Math.Min(Environment.ProcessorCount, 8);
                if (args.Length == 3 && args[1] == "--workers"
                    && int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int asked)
                    && asked is >= 1 and <= MostWorkers)
                {
                    workers = asked;
                }
                else if (args.Length != 1)
                {
                    log(Usage);
                    return JudgeCommand.ExitUsage;
                }

                log(Versions());
                return await JudgeCommand.RunAsync(Console.OpenStandardInput(), output, folder: null, workers, log);
            }

            if (args.Length == 4 && args[0] == "cases"
                && ulong.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed)
                && int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                && !string.IsNullOrWhiteSpace(args[3]))
            {
                log(Versions());
                return CasesCommand.Run(seed, count, args[3], log);
            }

            log(Usage);
            return JudgeCommand.ExitUsage;
        }

        // What a comparison needs to name: this program, the build of the game it judges with and the rules it offers.
        private static string Versions()
        {
            string game = typeof(OrtrPackage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? GameVersion.Fallback;
            return $"[INFO] OpenRT.Judge program {ReplayJudge.ProgramVersion}, game {game}, " +
                $"Rhythm Judge RhythmTyper '{RhythmJudgeRules.RhythmTyperVersion}', " +
                $"Mania '{VsrgRhythmJudgeRuleset.Version}', R{R7Evaluator.Level} '{R7Evaluator.Version}'";
        }
    }
}
