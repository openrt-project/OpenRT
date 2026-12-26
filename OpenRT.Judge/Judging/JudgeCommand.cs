using System.Text;
using System.Threading.Channels;

namespace OpenRT.Judge.Judging
{
    /// <summary>
    /// The <c>judge</c> command: one job per line of the input, one result line per job, in the same order. Jobs are judged on
    /// several threads, and only as many are read ahead as are being judged, so memory does not grow with their number.
    /// </summary>
    internal static class JudgeCommand
    {
        /// <summary>Every line is written, and at least one says that its job could not be judged.</summary>
        public const int ExitSomeFailed = 1;

        /// <summary>The input could not be read or the output could not be written.</summary>
        public const int ExitUnusable = 4;

        public const int ExitUsage = 64;

        // How many jobs may be read and not yet written, for each worker.
        private const int ReadAhead = 4;

        /// <summary>A judged line and whether its job was judged.</summary>
        internal readonly record struct Answer(byte[] Line, bool Judged);

        public static async Task<int> RunAsync(Stream input, Stream output, string? folder, int workers, Action<string> log)
        {
            var answers = Channel.CreateBounded<Task<Answer>>(workers * ReadAhead);
            using var stopped = new CancellationTokenSource();
            using var atWork = new SemaphoreSlim(workers);
            Task reading = Task.Run(async () =>
            {
                Exception? failed = null;
                try
                {
                    using var reader = new StreamReader(input, new UTF8Encoding(false), leaveOpen: true);
                    int number = 0;
                    while (reader.ReadLine() is { } line)
                    {
                        number++;
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        await atWork.WaitAsync(stopped.Token);
                        int at = number;
                        await answers.Writer.WriteAsync(Task.Run(() =>
                        {
                            try { return AnswerTo(line, at, folder, log); }
                            finally { atWork.Release(); }
                        }), stopped.Token);
                    }
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException)
                {
                    failed = ex;
                }
                finally
                {
                    answers.Writer.Complete(failed);
                }
            });

            int failedJobs = 0;
            try
            {
                await foreach (Task<Answer> next in answers.Reader.ReadAllAsync())
                {
                    Answer answer = await next;
                    if (!answer.Judged) failedJobs++;
                    output.Write(answer.Line);
                    output.WriteByte((byte)'\n');
                    // A caller that waits for an answer before it sends the next job gets it at once.
                    if (!answers.Reader.TryPeek(out Task<Answer>? following) || !following.IsCompleted) output.Flush();
                }
                output.Flush();
                await reading;
            }
            catch (IOException ex)
            {
                await stopped.CancelAsync();
                log($"[ERROR] ERR_JUDGE_STREAM: {ex.Message}");
                return ExitUnusable;
            }

            if (failedJobs > 0) log($"[WARN] ERR_JUDGE_JOBS_FAILED: {failedJobs} jobs could not be judged");
            return failedJobs == 0 ? 0 : ExitSomeFailed;
        }

        /// <summary>The answer to one line of the input. A job that cannot be judged is answered with its error code.</summary>
        public static Answer AnswerTo(string line, int number, string? folder, Action<string> log)
        {
            string? id = null;
            try
            {
                JudgeJob job = JudgeJson.ReadJob(line);
                id = job.Id;
                return new Answer(JudgeJson.Result(id, ReplayJudge.Judge(job, folder)), Judged: true);
            }
            catch (JudgeJson.InvalidJobException ex)
            {
                log($"[WARN] line {number}: {ex.Message}");
                return new Answer(JudgeJson.Error(ex.Id, "ERR_JUDGE_JOB_INVALID"), Judged: false);
            }
            catch (JudgeException ex)
            {
                log($"[WARN] line {number}: {ex.Message}");
                return new Answer(JudgeJson.Error(id, ex.Code), Judged: false);
            }
            // The last catch of one job: a fault nobody foresaw must not end the run of the other jobs.
            catch (Exception ex)
            {
                log($"[ERROR] line {number}: ERR_JUDGE_INTERNAL: {ex}");
                return new Answer(JudgeJson.Error(id, "ERR_JUDGE_INTERNAL"), Judged: false);
            }
        }
    }
}
