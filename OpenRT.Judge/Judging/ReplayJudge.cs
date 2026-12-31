using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;

namespace OpenRT.Judge.Judging
{
    /// <summary>A job that cannot be judged. <see cref="Code"/> goes into its line of the output, the message to the log.</summary>
    internal sealed class JudgeException : Exception
    {
        public JudgeException(string code, string message, Exception? inner = null) : base($"{code}: {message}", inner) => Code = code;

        public string Code { get; }
    }

    /// <summary>
    /// Judges one job with the game's own judges and keeps every result they tell. Nothing here judges: the numbers are those
    /// of <see cref="OrtrPackage"/> and <see cref="R7Evaluator"/>.
    /// </summary>
    internal static class ReplayJudge
    {
        /// <summary>Raised when the output changes for the same input, other than through a rules version.</summary>
        public const int ProgramVersion = 1;

        /// <summary>Judges <paramref name="job"/>, whose paths are taken from <paramref name="folder"/> when one is given.</summary>
        /// <exception cref="JudgeException">The job cannot be judged.</exception>
        public static JudgedJob Judge(JudgeJob job, string? folder)
        {
            string chartPath = Resolve(folder, job.Chart);
            OrtmChart chart = ReadChart(chartPath, job.Index);
            OrtrReplay replay = ReadReplay(Resolve(folder, job.Replay));

            if (replay.Ruleset is not (OrtrReplay.RulesetRhythmJudgeTyping or OrtrReplay.RulesetRhythmJudgeLanes)
                || replay.RulesVersion != OrtrPackage.RhythmJudgeRulesVersion)
            {
                throw new JudgeException("ERR_JUDGE_RULESET_UNSUPPORTED",
                    $"ruleset {replay.Ruleset} version {replay.RulesVersion} is not offered; only Rhythm Judge, rulesets 4 and 5, version {OrtrPackage.RhythmJudgeRulesVersion}");
            }

            try
            {
                JudgedPlay own = Play(replay, chart);
                JudgedPlay? atR7 = CanJudgeAtR7(replay, chartPath, job.Index)
                    ? Play(R7Evaluator.AsRhythmJudge(replay, R7Evaluator.Level), chart)
                    : null;
                string hash = chart.ChartHash is { Length: > 0 } identity ? identity
                    : throw new JudgeException("ERR_JUDGE_CHART_UNREADABLE", "the chart has no identity");
                return new JudgedJob(
                    hash,
                    replay.ChartHashHex is { } named ? named == hash : null,
                    replay.Ruleset,
                    replay.RulesVersion,
                    replay.RhythmJudgeLevel!.Value,
                    own,
                    atR7);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException or OverflowException)
            {
                throw new JudgeException("ERR_JUDGE_PLAY_UNJUDGEABLE", ex.Message, ex);
            }
        }

        private static string Resolve(string? folder, string path) => folder is null ? path : Path.Combine(folder, path);

        private static OrtmChart ReadChart(string path, int index)
        {
            OrtmReadResult read;
            try
            {
                read = OrtmPackage.Read(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or NotSupportedException or OverflowException)
            {
                throw new JudgeException("ERR_JUDGE_CHART_UNREADABLE", ex.Message, ex);
            }

            return index < read.Map.Charts.Count
                ? read.Map.Charts[index]
                : throw new JudgeException("ERR_JUDGE_NO_SUCH_CHART", $"chart {index} of {read.Map.Charts.Count} in {path}");
        }

        private static OrtrReplay ReadReplay(string path)
        {
            try
            {
                return OrtrPackage.Read(path).Replay;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or NotSupportedException or OverflowException)
            {
                throw new JudgeException("ERR_JUDGE_REPLAY_UNREADABLE", ex.Message, ex);
            }
        }

        // Only a converted replay can be refused, and then the game is asked with the chart as it loads one.
        private static bool CanJudgeAtR7(OrtrReplay replay, string chartPath, int index) =>
            replay.Origin != OrtrReplay.OriginRhythmTyper
            || (OrtmPackage.LoadDifficulty(chartPath, index) is { } difficulty && R7Evaluator.CanJudge(replay, difficulty));

        private static JudgedPlay Play(OrtrReplay replay, OrtmChart chart) =>
            replay.IsVsrgRuleset ? PlayLanes(replay, chart) : PlayTyping(replay, chart);

        private static JudgedPlay PlayTyping(OrtrReplay replay, OrtmChart chart)
        {
            var sections = new TickJudgeTypingSection[chart.TypingSections.Count];
            for (int i = 0; i < sections.Length; i++)
            {
                var section = chart.TypingSections[i];
                sections[i] = new TickJudgeTypingSection(section.StartTicks, section.EndTicks, section.Text);
            }
            // The judge counts only the sections it keeps; the output names a section by its place in the chart.
            var kept = TickJudge.PrepareTypingSections(sections);

            var results = new List<JudgedResult>();
            OrtrRejudgeResult rejudged = OrtrPackage.RejudgeTyping(replay, chart, judgment =>
            {
                // A hold let go early is told as well, and is no result.
                if (judgment.Result == HitResult.None) return;

                bool section = judgment.Kind is TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout;
                results.Add(new JudgedResult(
                    section ? kept[judgment.TargetIndex].SourceIndex : judgment.TargetIndex,
                    section ? ResultKind.Section : judgment.IsRelease ? ResultKind.Release : ResultKind.Press,
                    judgment.Result,
                    section || judgment.Result == HitResult.Miss ? null : judgment.ErrorTicks,
                    judgment.Points,
                    judgment.JudgedAtTicks));
            });

            return Judged(results, rejudged.Summary, mineHits: 0);
        }

        private static JudgedPlay PlayLanes(OrtrReplay replay, OrtmChart chart)
        {
            // The judge numbers the notes left after the chart mods, and no-mines is the one mod that leaves any out.
            bool noMines = VsrgChartTransforms.TryParseFromMods(replay.Mods, out VsrgTransformOptions options) && options.NoMines;
            var places = new List<int>(chart.Notes.Count);
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                if (!noMines || chart.Notes[i].Kind != OrtmNoteKind.Mine) places.Add(i);
            }

            var results = new List<JudgedResult>();
            var (summary, rejudged) = OrtrPackage.RejudgeVsrg(replay, chart, onResult: (made, worth) =>
            {
                int note = places[made.NoteIndex];
                results.Add(made.IsMineHit
                    ? new JudgedResult(note, ResultKind.Mine, null, made.ErrorTicks, null, made.ChartTicks)
                    : new JudgedResult(
                        note,
                        made.IsRollEnd ? ResultKind.End : made.IsRelease ? ResultKind.Release : ResultKind.Press,
                        made.Judgement,
                        made.IsRollEnd || made.Judgement == HitResult.Miss ? null : made.ErrorTicks,
                        worth,
                        made.ChartTicks));
            });

            return Judged(results, rejudged.Summary, summary.MineHits);
        }

        private static JudgedPlay Judged(List<JudgedResult> results, TickJudgeSummary totals, int mineHits)
        {
            // The grade of a play as R7Evaluator works it out.
            string grade = RhythmJudgeRules.GradeOf(
                totals.AccuracyE5 / 100_000.0, totals.Great + totals.Good + totals.Bad + totals.Miss + mineHits);
            return new JudgedPlay(results, totals, mineHits, grade);
        }
    }
}
