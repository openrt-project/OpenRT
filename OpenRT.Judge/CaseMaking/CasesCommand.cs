using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Judge.Judging;
using OpenRT.Storage;

namespace OpenRT.Judge.CaseMaking
{
    /// <summary>
    /// The <c>cases</c> command: writes a folder of cases, the ones made by hand and then as many seeded ones as asked, with the
    /// result lines of <c>judge</c> for them (README.md). A seed and a count give the same bytes on every system.
    /// </summary>
    internal static class CasesCommand
    {
        public const string JobsFile = "jobs.jsonl";
        public const string ExpectedFile = "expected.jsonl";
        public const string AboutFile = "cases.json";
        public const string RulesFile = "README.md";

        private const string Charts = "charts";
        private const string Replays = "replays";

        public static int Run(ulong seed, int count, string folder, Action<string> log)
        {
            try
            {
                if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    log($"[ERROR] ERR_JUDGE_CASES_FOLDER_NOT_EMPTY: {folder} holds files; cases are written into a new or empty folder");
                    return JudgeCommand.ExitUnusable;
                }

                List<RuleCase> rules = RuleCases.All().ToList();
                IEnumerable<CaseFiles> cases = rules.Select(rule => rule.Build())
                    .Concat(Enumerable.Range(0, count).Select(index => SeededCases.Make(seed, index)));
                int failed = Write(folder, cases, log);
                WriteText(folder, AboutFile,
                    $"{{\"program\":{ReplayJudge.ProgramVersion}," +
                    $"\"rhythmTyperRulesVersion\":\"{RhythmJudgeRules.RhythmTyperVersion}\"," +
                    $"\"maniaRulesVersion\":\"{VsrgRhythmJudgeRuleset.Version}\"," +
                    $"\"r7Version\":\"{R7Evaluator.Version}\",\"seed\":{seed},\"count\":{count}}}\n");
                WriteText(folder, RulesFile, RuleTable(rules));

                log($"[INFO] {folder}: {rules.Count} cases made by hand and {count} from seed {seed}");
                if (failed == 0) return 0;

                log($"[ERROR] ERR_JUDGE_CASES_UNJUDGEABLE: {failed} cases could not be judged");
                return JudgeCommand.ExitSomeFailed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[ERROR] ERR_JUDGE_CASES_WRITE: {folder}: {ex.Message}");
                return JudgeCommand.ExitUnusable;
            }
        }

        /// <summary>
        /// Writes the charts, replays, jobs and expected results of <paramref name="cases"/> into <paramref name="folder"/> and
        /// returns how many could not be judged.
        /// </summary>
        public static int Write(string folder, IEnumerable<CaseFiles> cases, Action<string> log)
        {
            Directory.CreateDirectory(Path.Combine(folder, Charts));
            Directory.CreateDirectory(Path.Combine(folder, Replays));
            using var jobs = new FileStream(Path.Combine(folder, JobsFile), FileMode.CreateNew);
            using var expected = new FileStream(Path.Combine(folder, ExpectedFile), FileMode.CreateNew);

            int number = 0;
            int failed = 0;
            foreach (CaseFiles made in cases)
            {
                // The paths of a job are written with '/', which Windows takes as well.
                string chart = $"{Charts}/{made.Id}{OrtmPackage.Extension}";
                string replay = $"{Replays}/{made.Id}{OrtrPackage.Extension}";
                File.WriteAllBytes(Path.Combine(folder, chart), made.Chart);
                File.WriteAllBytes(Path.Combine(folder, replay), made.Replay);

                string job = JobLine(made, chart, replay);
                jobs.Write(Encoding.UTF8.GetBytes(job + "\n"));
                JudgeCommand.Answer answer = JudgeCommand.AnswerTo(job, ++number, folder, log);
                if (!answer.Judged) failed++;
                expected.Write(answer.Line);
                expected.WriteByte((byte)'\n');
            }
            return failed;
        }

        private static string JobLine(CaseFiles made, string chart, string replay)
        {
            var buffer = new MemoryStream();
            // Kept readable: the purpose of a case is for people.
            using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                json.WriteString("id", made.Id);
                json.WriteString("chart", chart);
                json.WriteNumber("index", 0);
                json.WriteString("replay", replay);
                json.WriteString("group", made.Group);
                json.WriteString("for", made.Purpose);
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        private static string RuleTable(IReadOnlyList<RuleCase> rules)
        {
            var cases = new Dictionary<(string Heading, string Rule), List<string>>();
            foreach (RuleCase made in rules)
            {
                foreach (var rule in made.Rules)
                {
                    if (!cases.TryGetValue(rule, out List<string>? ids)) cases[rule] = ids = new List<string>();
                    ids.Add(made.Id);
                }
            }

            var text = new StringBuilder();
            text.Append("# Rules and their cases\n\n");
            text.Append("Written by `OpenRT.Judge cases`; change the cases in `OpenRT.Judge/CaseMaking`, not this file.\n");
            text.Append("The rules are those of [the replay format](../../docs/formats/ortr.md), under its headings.\n\n");
            text.Append("| Heading | Rule | Cases |\n|---|---|---|\n");
            foreach (var group in cases.GroupBy(entry => entry.Key.Heading))
            {
                foreach (var (rule, ids) in group)
                {
                    // A run of edge cases, one for each level, is named by its ends.
                    var names = ids.GroupBy(id => id.Contains("-edges-r") ? id[..id.LastIndexOf('r')] : id)
                        .Select(run => run.Count() > 2 ? $"`{run.First()}` to `{run.Last()}`" : string.Join(", ", run.Select(id => $"`{id}`")));
                    text.Append("| ").Append(rule.Heading).Append(" | ").Append(rule.Rule).Append(" | ")
                        .Append(string.Join(", ", names)).Append(" |\n");
                }
            }

            text.Append("\n## Rules no file can reach\n\n| Heading | Rule | Why |\n|---|---|---|\n");
            foreach (var (heading, rule, why) in RuleCases.Unreachable)
                text.Append("| ").Append(heading).Append(" | ").Append(rule).Append(" | ").Append(why).Append(" |\n");
            return text.ToString();
        }

        private static void WriteText(string folder, string name, string text) =>
            File.WriteAllBytes(Path.Combine(folder, name), Encoding.UTF8.GetBytes(text));
    }
}
