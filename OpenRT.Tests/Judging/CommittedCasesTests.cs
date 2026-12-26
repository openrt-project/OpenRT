using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Judge.CaseMaking;
using OpenRT.Judge.Judging;
using OpenRT.Snapshots;
using OpenRT.Storage;

namespace OpenRT.Tests.Judging
{
    /// <summary>
    /// The committed cases other programs check themselves with (OpenRT.Judge/README.md, which also says what to do when a
    /// rule changes on purpose). Every test reads all of them, and a missing file fails.
    /// </summary>
    [TestFixture]
    public class CommittedCasesTests
    {
        private const ulong Seed = 20261226;
        private const int Count = 80;

        private const string Renew =
            "A changed rule needs a new rules version and new cases: see \"The committed cases\" in OpenRT.Judge/README.md.";

        private string temporary = "";

        private static string Committed => Path.Combine(
            SourceCheckout.FindRoot(AppContext.BaseDirectory) ?? throw new InvalidOperationException("ERR_TEST_NO_CHECKOUT"),
            "OpenRT.Judge", "Cases");

        [SetUp]
        public void SetUp() =>
            temporary = Path.Combine(Path.GetTempPath(), "openrt-judge-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }

        private static string[] Files(string folder) => Directory
            .GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Under a culture that writes a minus sign of its own, which must not reach a file.
        [Test]
        [SetCulture("sv-SE")]
        public void TheCommittedCasesAreTheOnesTheirSeedMakes()
        {
            var log = new List<string>();

            int exit = CasesCommand.Run(Seed, Count, temporary, log.Add);

            Assert.That(exit, Is.Zero, string.Join('\n', log));
            Assert.That(Files(Committed), Is.EqualTo(Files(temporary)), Renew);
            Assert.Multiple(() =>
            {
                foreach (string file in Files(temporary))
                {
                    Assert.That(File.ReadAllBytes(Path.Combine(Committed, file)),
                        Is.EqualTo(File.ReadAllBytes(Path.Combine(temporary, file))), $"{file}. {Renew}");
                }
            });
        }

        [TestCase(1)]
        [TestCase(8)]
        public async Task JudgingTheCommittedJobsGivesTheExpectedBytes(int workers)
        {
            using var jobs = File.OpenRead(Path.Combine(Committed, CasesCommand.JobsFile));
            var output = new MemoryStream();

            int exit = await JudgeCommand.RunAsync(jobs, output, Committed, workers, _ => { });

            Assert.That(exit, Is.Zero);
            Assert.That(output.ToArray(),
                Is.EqualTo(File.ReadAllBytes(Path.Combine(Committed, CasesCommand.ExpectedFile))), Renew);
        }

        private static IEnumerable<(string Id, JudgeJob Job)> CommittedJobs() =>
            File.ReadLines(Path.Combine(Committed, CasesCommand.JobsFile))
                .Select(JudgeJson.ReadJob)
                .Select(job => (job.Id!, job));

        [Test]
        public void EveryCommittedPlayGivesWhatTheGameGives()
        {
            var jobs = CommittedJobs().ToList();
            Assert.That(jobs, Has.Count.EqualTo(RuleCases.All().Count() + Count));

            Assert.Multiple(() =>
            {
                foreach (var (id, job) in jobs)
                {
                    string chartPath = Path.Combine(Committed, job.Chart);
                    OrtrReplay replay = OrtrPackage.Read(Path.Combine(Committed, job.Replay)).Replay;
                    JudgedJob judged = ReplayJudge.Judge(job, Committed);

                    TickJudgeSummary game = OrtrPackage.Rejudge(replay, OrtmPackage.Read(chartPath).Map.Charts[job.Index]).Summary;
                    Assert.That(judged.Own.Totals, Is.EqualTo(game), id);

                    R7Result r7 = R7Evaluator.Judge(replay, OrtmPackage.LoadDifficulty(chartPath, job.Index)!)!;
                    TickJudgeSummary at = judged.AtR7!.Totals;
                    Assert.That(
                        new R7Result(at.Score, at.AccuracyE5, judged.AtR7.Grade, (int)at.Marvelous, (int)at.Perfect,
                            (int)at.Great, (int)at.Good, (int)at.Bad, (int)at.Miss),
                        Is.EqualTo(r7), id);
                }
            });
        }

        [Test]
        public void TheTotalsOfEveryCommittedPlayFollowFromItsResults()
        {
            Assert.Multiple(() =>
            {
                foreach (var (id, job) in CommittedJobs())
                {
                    JudgedJob judged = ReplayJudge.Judge(job, Committed);
                    foreach (JudgedPlay play in new[] { judged.Own, judged.AtR7! })
                    {
                        var results = play.Results.Where(result => result.Kind != ResultKind.Mine).ToList();
                        foreach (HitResult judgment in new[]
                        {
                            HitResult.Marvelous, HitResult.Perfect, HitResult.Great, HitResult.Good, HitResult.Bad, HitResult.Miss
                        })
                        {
                            long count = judgment switch
                            {
                                HitResult.Marvelous => play.Totals.Marvelous,
                                HitResult.Perfect => play.Totals.Perfect,
                                HitResult.Great => play.Totals.Great,
                                HitResult.Good => play.Totals.Good,
                                HitResult.Bad => play.Totals.Bad,
                                _ => play.Totals.Miss
                            };
                            Assert.That(results.Count(result => result.Judgment == judgment), Is.EqualTo(count), id);
                        }

                        long sum = results.Sum(result => result.Worth!.Value) - (35_000_000L * play.MineHits);
                        long accuracy = results.Count > 0
                            ? Math.Max(0, sum) / results.Count
                            : play.MineHits > 0 ? 0 : RhythmJudgeRules.FullPoints;
                        Assert.That(play.Totals.AccuracyE5, Is.EqualTo(accuracy), id);
                        Assert.That(play.Results.Count(result => result.Kind == ResultKind.Mine), Is.EqualTo(play.MineHits), id);
                    }
                }
            });
        }

        // The program as another program runs it: a process of its own, fed through its standard input.
        [Test]
        public async Task TheProgramAnswersTheCommittedJobsAndStartsNothingOfTheGame()
        {
            string program = Path.Combine(AppContext.BaseDirectory, "OpenRT.Judge.dll");
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                ArgumentList = { program, "judge", "--workers", "3" },
                WorkingDirectory = Committed,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            // Linux then names every native library the process loads on its error output.
            if (OperatingSystem.IsLinux()) start.Environment["LD_DEBUG"] = "libs";
            using var process = Process.Start(start)!;

            var output = new MemoryStream();
            Task reading = process.StandardOutput.BaseStream.CopyToAsync(output);
            Task<string> messages = process.StandardError.ReadToEndAsync();
            await using (var jobs = File.OpenRead(Path.Combine(Committed, CasesCommand.JobsFile)))
                await jobs.CopyToAsync(process.StandardInput.BaseStream);
            process.StandardInput.Close();
            await reading;
            string log = await messages;
            await process.WaitForExitAsync();

            Assert.That(process.ExitCode, Is.Zero, log);
            Assert.That(output.ToArray(), Is.EqualTo(File.ReadAllBytes(Path.Combine(Committed, CasesCommand.ExpectedFile))));
            Assert.That(log, Does.Contain("OpenRT.Judge program 1"));
            if (OperatingSystem.IsLinux())
            {
                var loaded = Regex.Matches(log, @"calling init: (\S+)").Select(match => match.Groups[1].Value).ToList();
                Assert.That(loaded, Is.Not.Empty);
                Assert.That(loaded.Where(path => path.StartsWith(AppContext.BaseDirectory, StringComparison.Ordinal)
                        || Regex.IsMatch(Path.GetFileName(path), "SDL|bass|vulkan|Skia|HarfBuzz|sqlite|avcodec|libGL|libEGL")),
                    Is.Empty);
            }
        }
    }
}
