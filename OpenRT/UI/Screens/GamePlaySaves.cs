using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Storage;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;

namespace OpenRT
{
    // Saving a finished play, and what the player hears when that fails.
    public partial class Game
    {
        /// <summary>
        /// Saves a finished play in the background (update thread). What becomes of it is shown on the results of
        /// <paramref name="resultGeneration"/>, or in a notice once those are gone.
        /// </summary>
        private void SaveFinishedPlay(FinishedPlay play, int resultGeneration)
        {
            // With nothing judged, as on a chart without notes, the accuracy reads as 100 %, so such a play is not kept.
            if (play.Replay.Results is { } results && results.Counts.All(count => count == 0)) return;

            var saveTask = Task.Run(async () =>
            {
                var outcome = await PlaySaver.SaveAsync(dataRoot, playStore, play, path => ShowSavedReplay(path, resultGeneration)).ConfigureAwait(false);
                if (outcome != PlaySaveOutcome.Saved) TellUnsaved(play, outcome, resultGeneration);
                if (outcome != PlaySaveOutcome.NothingSaved) PlaysChanged();
            });

            lock (pendingReplaySavesLock)
            {
                pendingReplaySaves.RemoveAll(t => t.IsCompleted);
                if (!saveTask.IsCompleted)
                    pendingReplaySaves.Add(saveTask);
            }
        }

        /// <summary>The button of the results: the play they show is saved once more (update thread).</summary>
        private void SavePlayAgain()
        {
            int generation = Volatile.Read(ref resultsGeneration);
            // Gone while a save is under way, so that a second press starts no other.
            if (playResult?.Unsaved is not { } play) return;
            if (TryUpdatePlayResult(generation, cur => cur with { Unsaved = null, SaveNotice = PlaySaveNotice.SavingAgain }))
                SaveFinishedPlay(play, generation);
        }

        private void ShowSavedReplay(string replayPath, int resultGeneration)
        {
            bool shown = TryUpdatePlayResult(resultGeneration, cur => cur with
            {
                ReplayPath = replayPath,
                CanExport = true,
                CanWatchReplay = true,
                Unsaved = null,
                SaveNotice = PlaySaveNotice.None
            });
            // The button to save again is gone, and the focus must not stay on it.
            if (shown && resultsControls.FocusedAction == PlayResult.SaveAgainAction) resultsControls.SetFocus(PlayResult.DoneAction);
        }

        private void TellUnsaved(FinishedPlay play, PlaySaveOutcome outcome, int resultGeneration)
        {
            bool scoreKept = outcome == PlaySaveOutcome.ReplayUnsaved;
            if (TryUpdatePlayResult(resultGeneration, cur => cur with
                {
                    Unsaved = play,
                    SaveNotice = scoreKept ? PlaySaveNotice.ReplayUnsaved : PlaySaveNotice.PlayUnsaved
                }))
                return;
            notificationOverlay.Post(
                Texts.Results.LastPlayTitle(),
                scoreKept ? Texts.Results.LastReplayLost() : Texts.Results.LastPlayLost(),
                ToastType.Warning,
                ToastMetrics.ActionDurationMs);
        }
    }
}
