using System;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storage
{
    /// <summary>A play that is over and not saved yet, with everything saving it takes.</summary>
    /// <param name="Judging">The play judged at R7, which the results ask for as well.</param>
    public sealed record FinishedPlay(
        OrtrReplay Replay, BeatmapSet Set, BeatmapDifficulty Difficulty, double? OdOverride, Task<R7Judgement?> Judging);

    /// <summary>What was kept of a play.</summary>
    public enum PlaySaveOutcome
    {
        /// <summary>The replay file is written; its score is in the database, or is read from the file at the next start.</summary>
        Saved,

        /// <summary>The score is in the database, but the replay file could not be written.</summary>
        ReplayUnsaved,

        /// <summary>Neither could be written.</summary>
        NothingSaved
    }

    /// <summary>Saves a finished play: its replay as a file and its score in the database.</summary>
    public static class PlaySaver
    {
        /// <summary>
        /// Saves <paramref name="play"/>, on a worker thread because it waits for the disk. A failure is logged and told by the
        /// outcome, never thrown. After any outcome but <see cref="PlaySaveOutcome.Saved"/> the same play can be saved again:
        /// a score kept without its replay is then given the file and does not become a second play.
        /// </summary>
        /// <param name="replayWritten">Called with the file's path in the data folder as soon as it is there.</param>
        public static async Task<PlaySaveOutcome> SaveAsync(string dataRoot, PlayStore plays, FinishedPlay play, Action<string> replayWritten)
        {
            string? title = string.IsNullOrWhiteSpace(play.Set.Meta.SongName) ? play.Difficulty.Name : play.Set.Meta.SongName;
            ReplayWriteResult? written = null;
            try
            {
                written = ReplayPath.WriteAtomic(dataRoot, play.Replay, title);
                replayWritten(written.RelativePath);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_REPLAY_SAVE_FAILED: {ex.GetType().Name}: {ex.Message}");
            }

            try
            {
                var file = written ?? ReplayPath.Unwritten(dataRoot, play.Replay, title);
                var record = PlayEvaluator.Evaluate(
                    play.Replay,
                    file.RelativePath,
                    file.ReplaySha256,
                    file.FileLength,
                    file.WriteTicks,
                    play.Set,
                    play.Difficulty,
                    odOverride: play.OdOverride,
                    fallbackPlayedAtUtc: written != null ? new DateTimeOffset(written.WriteTicks, TimeSpan.Zero) : DateTimeOffset.UtcNow,
                    judged: await play.Judging.ConfigureAwait(false));
                await plays.UpsertAsync(record).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_PLAY_SAVE_FAILED: {ex.GetType().Name}: {ex.Message}");
                // A replay file without a row is found by the scan of the next start (ReplayRepairScanner).
                return written != null ? PlaySaveOutcome.Saved : PlaySaveOutcome.NothingSaved;
            }
            return written != null ? PlaySaveOutcome.Saved : PlaySaveOutcome.ReplayUnsaved;
        }
    }
}
