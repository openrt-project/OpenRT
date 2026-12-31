using System;
using System.IO;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Storage
{
    /// <summary>A play that is over, with everything saving it takes and what is saved of it already.</summary>
    /// <param name="Judging">The play judged at R7, which the results ask for as well.</param>
    /// <param name="Written">The replay file, once it is written.</param>
    /// <param name="ScorePath">The replay path the score is in the database under, once it is there.</param>
    public sealed record FinishedPlay(
        OrtrReplay Replay, BeatmapSet Set, BeatmapDifficulty Difficulty, double? OdOverride, Task<R7Judgement?> Judging,
        ReplayWriteResult? Written = null, string? ScorePath = null, string? PlayerName = null)
    {
        public PlaySaveOutcome Outcome => (Written, ScorePath) switch
        {
            (null, null) => PlaySaveOutcome.NothingSaved,
            (null, _) => PlaySaveOutcome.ReplayUnsaved,
            (_, null) => PlaySaveOutcome.ScoreUnsaved,
            _ => PlaySaveOutcome.Saved
        };
    }

    /// <summary>What is saved of a play.</summary>
    public enum PlaySaveOutcome
    {
        /// <summary>The replay file is written and the score is in the database.</summary>
        Saved,

        /// <summary>The score is in the database, but the replay file could not be written.</summary>
        ReplayUnsaved,

        /// <summary>
        /// The replay file is written, but the score is not in the database. The scan of the next start
        /// (<see cref="ReplayRepairScanner"/>) reads it from the file.
        /// </summary>
        ScoreUnsaved,

        /// <summary>Neither could be written.</summary>
        NothingSaved
    }

    /// <summary>Saves a finished play: its replay as a file and its score in the database.</summary>
    public static class PlaySaver
    {
        /// <summary>
        /// Saves what is missing of <paramref name="play"/>, on a worker thread because it waits for the disk, and returns the
        /// play with what is saved of it now. A failure is logged and never thrown. The returned play can be saved again: what
        /// is saved already stays as it is, and the play keeps its one row in the database.
        /// </summary>
        /// <param name="replayWritten">Called with the file's path in the data folder as soon as it is there.</param>
        public static async Task<FinishedPlay> SaveAsync(string dataRoot, PlayStore plays, FinishedPlay play, Action<string> replayWritten)
        {
            string? title = string.IsNullOrWhiteSpace(play.Set.TitleOf(play.Difficulty)) ? play.Difficulty.Name : play.Set.TitleOf(play.Difficulty);
            // A file written earlier may have gone with its drive since.
            if (play.Written is { } earlier && !File.Exists(earlier.FullPath)) play = play with { Written = null };
            try
            {
                if (play.Written == null) play = play with { Written = ReplayPath.WriteAtomic(dataRoot, play.Replay, title) };
                replayWritten(play.Written.RelativePath);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_REPLAY_SAVE_FAILED: {ex.GetType().Name}: {ex.Message}");
            }

            try
            {
                if (play.ScorePath == null)
                    return play with { ScorePath = await SaveScoreAsync(dataRoot, plays, play, title).ConfigureAwait(false) };

                // The score was saved before the file, which can have been given another name than the score expected.
                if (play.Written is { } file)
                {
                    await plays.UpdateFilesAsync(new[] { new PlayFileChange(play.ScorePath, file.RelativePath, file.FileLength, file.WriteTicks) }).ConfigureAwait(false);
                    return play with { ScorePath = file.RelativePath };
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[ERROR] ERR_PLAY_SAVE_FAILED: {ex.GetType().Name}: {ex.Message}");
            }
            return play;
        }

        private static async Task<string> SaveScoreAsync(string dataRoot, PlayStore plays, FinishedPlay play, string? title)
        {
            var file = play.Written ?? ReplayPath.Unwritten(dataRoot, play.Replay, title);
            var record = PlayEvaluator.Evaluate(
                play.Replay,
                file.RelativePath,
                file.ReplaySha256,
                file.FileLength,
                file.WriteTicks,
                play.Set,
                play.Difficulty,
                odOverride: play.OdOverride,
                fallbackPlayedAtUtc: play.Written != null ? new DateTimeOffset(file.WriteTicks, TimeSpan.Zero) : DateTimeOffset.UtcNow,
                judged: await play.Judging.ConfigureAwait(false),
                playerName: play.PlayerName);
            await plays.ChartNotes.SaveAsync(play.Difficulty).ConfigureAwait(false);
            await plays.UpsertAsync(record).ConfigureAwait(false);
            return file.RelativePath;
        }
    }
}
