using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Judge.CaseMaking;
using OpenRT.Judge.Judging;

namespace OpenRT.Tests.Judging
{
    /// <summary>The program that judges replays without the game (OpenRT.Judge), on plays these tests make.</summary>
    [TestFixture]
    public class JudgeProgramTests
    {
        private string temporary = "";

        [SetUp]
        public void SetUp() =>
            temporary = Path.Combine(Path.GetTempPath(), "openrt-judge-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }

        private static IEnumerable<TestCaseData> Rules() =>
            RuleCases.All().Select(made => new TestCaseData(made.Id).SetName($"{{m}}({made.Id})"));

        // What each rule gives is written down from the document, apart from the judges.
        [TestCaseSource(nameof(Rules))]
        public void ACaseMadeByHandGivesWhatTheDocumentSays(string id)
        {
            RuleCase made = RuleCases.All().Single(rule => rule.Id == id);
            CasesCommand.Write(temporary, new[] { made.Build() }, _ => { });

            JudgedJob judged = ReplayJudge.Judge(
                new JudgeJob(id, $"charts/{id}.ortm", 0, $"replays/{id}.ortr"), temporary);

            string[] sides = made.Expect.Split('|');
            string[] expected = sides[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            JudgedPlay play = judged.Own;
            string[] actual = play.Results.Select((result, i) => Token(result, i < expected.Length ? expected[i] : "")).ToArray();
            Assert.That(actual, Is.EqualTo(expected), string.Join(' ', play.Results.Select(result => Token(result, ":@"))));

            foreach (string total in sides.Length > 1 ? sides[1].Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>())
            {
                string name = total[..total.IndexOf('=')];
                string value = name switch
                {
                    "combo" => play.Totals.MaxCombo.ToString(),
                    "score" => play.Totals.Score.ToString(),
                    "accuracy" => play.Totals.AccuracyE5.ToString(),
                    "mines" => play.MineHits.ToString(),
                    "grade" => play.Grade,
                    _ => "unknown total"
                };
                Assert.That($"{name}={value}", Is.EqualTo(total));
            }
        }

        // A result as the cases write it, with the worth and the tick only where the expected token states them.
        private static string Token(JudgedResult result, string like)
        {
            string symbol = result.Kind switch
            {
                ResultKind.Press => "+",
                ResultKind.Release => "-",
                ResultKind.Section => "=",
                ResultKind.End => ">",
                _ => "*"
            };
            string token = $"{result.Note}{symbol}{result.Judgment?.ToString().ToLowerInvariant()}";
            if (like.Contains(':')) token += $":{result.Worth}";
            if (like.Contains('@')) token += $"@{result.At}";
            return token;
        }

        [TestCase(9_499_499, "A")]
        [TestCase(9_499_500, "SS")]
        [TestCase(8_999_499, "B")]
        [TestCase(8_999_500, "A")]
        [TestCase(7_999_499, "C")]
        [TestCase(7_999_500, "B")]
        [TestCase(6_999_499, "D")]
        [TestCase(6_999_500, "C")]
        public void TheGradeBordersAreTheOnesTheDocumentStates(int accuracy, string grade) =>
            Assert.That(RhythmJudgeRules.GradeOf(accuracy / 100_000.0, 0), Is.EqualTo(grade));

        [Test]
        public async Task AJobThatCannotBeJudgedIsAnsweredWithItsCodeAndTheOthersGoOn()
        {
            CasesCommand.Write(temporary, new[] { RuleCases.All().First().Build() }, _ => { });
            string good = File.ReadLines(Path.Combine(temporary, CasesCommand.JobsFile)).First();
            string id = JudgeJson.ReadJob(good).Id!;
            string chart = $"charts/{id}.ortm";
            string replay = $"replays/{id}.ortr";

            OrtrReplay other = OrtrPackage.Read(Path.Combine(temporary, replay)).Replay;
            other.Ruleset = OrtrReplay.RulesetOpenRt;
            // The older rules have no Rhythm Judge level.
            other.RhythmJudgeLevel = null;
            OrtrPackage.Write(Path.Combine(temporary, "other.ortr"), other);

            // The keyboard has no mines, so a chart with one has no identity to name in the answer.
            OrtmMap mined = OrtmPackage.Read(Path.Combine(temporary, chart)).Map;
            mined.Charts[0].Play.Notes = mined.Charts[0].Play.Notes
                .Select(note => new OrtmNote(note.StartTicks, note.Key, OrtmNoteKind.Mine)).ToList();
            File.WriteAllBytes(Path.Combine(temporary, "mined.ortm"), StoredZip.Pack(
                (OrtmPackage.MapEntryName, OrtmPackage.EncodeMapCbor(mined)), (mined.Audio, Array.Empty<byte>())));
            string Job(string name, string chartPath, int index, string replayPath) =>
                $"{{\"id\":\"{name}\",\"chart\":\"{chartPath}\",\"index\":{index},\"replay\":\"{replayPath}\"}}";
            string jobs = string.Join('\n',
                "not a job",
                "{\"id\":\"no-chart\",\"replay\":\"x\"}",
                "{\"id\":\"half-a-pair\",\"chart\":\"\\ud800\",\"replay\":\"x\"}",
                Job("missing", "nothing.ortm", 0, replay),
                Job("swapped", replay, 0, replay),
                Job("mined", "mined.ortm", 0, replay),
                Job("index", chart, 1, replay),
                Job("replay", chart, 0, chart),
                Job("ruleset", chart, 0, "other.ortr"),
                "",
                good) + "\n";
            var output = new MemoryStream();
            var log = new List<string>();

            int exit = await JudgeCommand.RunAsync(
                new MemoryStream(Encoding.UTF8.GetBytes(jobs)), output, temporary, 4, log.Add);

            string[] lines = Encoding.UTF8.GetString(output.ToArray()).TrimEnd('\n').Split('\n');
            Assert.That(exit, Is.EqualTo(JudgeCommand.ExitSomeFailed));
            Assert.That(lines.Take(9), Is.EqualTo(new[]
            {
                "{\"id\":null,\"program\":1,\"error\":\"ERR_JUDGE_JOB_INVALID\"}",
                "{\"id\":\"no-chart\",\"program\":1,\"error\":\"ERR_JUDGE_JOB_INVALID\"}",
                "{\"id\":\"half-a-pair\",\"program\":1,\"error\":\"ERR_JUDGE_JOB_INVALID\"}",
                "{\"id\":\"missing\",\"program\":1,\"error\":\"ERR_JUDGE_CHART_UNREADABLE\"}",
                "{\"id\":\"swapped\",\"program\":1,\"error\":\"ERR_JUDGE_CHART_UNREADABLE\"}",
                "{\"id\":\"mined\",\"program\":1,\"error\":\"ERR_JUDGE_CHART_UNREADABLE\"}",
                "{\"id\":\"index\",\"program\":1,\"error\":\"ERR_JUDGE_NO_SUCH_CHART\"}",
                "{\"id\":\"replay\",\"program\":1,\"error\":\"ERR_JUDGE_REPLAY_UNREADABLE\"}",
                "{\"id\":\"ruleset\",\"program\":1,\"error\":\"ERR_JUDGE_RULESET_UNSUPPORTED\"}"
            }));
            Assert.That(lines, Has.Length.EqualTo(10));
            Assert.That(lines[9], Is.EqualTo(File.ReadLines(Path.Combine(temporary, CasesCommand.ExpectedFile)).First()));
        }

        [Test]
        public async Task AnUnknownRuleVersionIsAnsweredWithRulesetUnsupported()
        {
            CasesCommand.Write(temporary, new[] { RuleCases.All().First().Build() }, _ => { });
            string good = File.ReadLines(Path.Combine(temporary, CasesCommand.JobsFile)).First();
            string id = JudgeJson.ReadJob(good).Id!;
            string chart = $"charts/{id}.ortm";
            string replay = $"replays/{id}.ortr";

            OrtrReplay future = OrtrPackage.Read(Path.Combine(temporary, replay)).Replay;
            future.RulesVersion = "2099-01-01";
            OrtrPackage.Write(Path.Combine(temporary, "future.ortr"), future);

            string jobs = $"{{\"id\":\"future\",\"chart\":\"{chart}\",\"index\":0,\"replay\":\"future.ortr\"}}\n";
            var output = new MemoryStream();
            var log = new List<string>();

            int exit = await JudgeCommand.RunAsync(
                new MemoryStream(Encoding.UTF8.GetBytes(jobs)), output, temporary, 2, log.Add);

            string line = Encoding.UTF8.GetString(output.ToArray()).TrimEnd('\n');
            Assert.That(exit, Is.EqualTo(JudgeCommand.ExitSomeFailed));
            Assert.That(line, Is.EqualTo("{\"id\":\"future\",\"program\":1,\"error\":\"ERR_JUDGE_RULESET_UNSUPPORTED\"}"));
        }

        [Test]
        public void CasesAreNotWrittenOverFiles()
        {
            Directory.CreateDirectory(temporary);
            File.WriteAllText(Path.Combine(temporary, "kept.txt"), "kept");

            int exit = CasesCommand.Run(1, 1, temporary, _ => { });

            Assert.That(exit, Is.EqualTo(JudgeCommand.ExitUnusable));
            Assert.That(Directory.GetFileSystemEntries(temporary).Select(Path.GetFileName), Is.EqualTo(new[] { "kept.txt" }));
        }

        [Test]
        public void ALongerRunStartsWithTheCasesOfAShorterOne()
        {
            var first = Enumerable.Range(0, 32).Select(index => SeededCases.Make(7, index)).ToList();
            var again = Enumerable.Range(0, 16).Select(index => SeededCases.Make(7, index)).ToList();

            Assert.Multiple(() =>
            {
                for (int i = 0; i < again.Count; i++)
                {
                    Assert.That(again[i].Chart, Is.EqualTo(first[i].Chart));
                    Assert.That(again[i].Replay, Is.EqualTo(first[i].Replay));
                }
            });
        }
    }
}
