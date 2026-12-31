using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Input;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;

namespace OpenRT
{
    // Saving a finished play, and what the player hears when that fails.
    public partial class Game
    {
        // In place of a generation of results, for a play that never shows any: no results on screen have it.
        private const int NoResults = -1;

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
                var kept = await PlaySaver.SaveAsync(dataRoot, playStore, play, path => ShowSavedReplay(path, resultGeneration)).ConfigureAwait(false);
                if (kept.Outcome == PlaySaveOutcome.Saved) ShowSaved(resultGeneration);
                else TellUnsaved(kept, resultGeneration);
                if (kept.ScorePath != null) PlaysChanged();
            });

            lock (pendingReplaySavesLock)
            {
                pendingReplaySaves.RemoveAll(t => t.IsCompleted);
                if (!saveTask.IsCompleted)
                    pendingReplaySaves.Add(saveTask);
            }
        }

        /// <summary>
        /// Ends the recording of a play that is left without its results (update thread, before anything of the play is
        /// cleared). A play with nothing left to judge is finished, so it is saved as if the results had been shown; one left
        /// before that is not kept.
        /// </summary>
        private void EndRecording()
        {
            if (currentScreen == ScreenState.Gameplay && replayRecorder.IsRecording && !IsWatchingReplay && CanSavePlays
                && currentBeatmapSet is { } set && currentDifficulty is { } diff && NothingLeftToJudge()
                && FinishRecording() is { } replay)
            {
                SaveFinishedPlay(
                    new FinishedPlay(
                        replay,
                        set,
                        diff,
                        playOdOverride,
                        JudgeAtR7InBackground(replay, diff),
                        PlayerName: replayRecorder.LastFinishedPlayerName ?? ActiveRecordedPlayerName()),
                    NoResults);
            }
            replayRecorder.Discard();
        }

        // The judge alone says so: the wait before the results only times when those come up.
        private bool NothingLeftToJudge() => activeGameMode is VsrgGameMode lanes
            ? lanes.EverythingJudgedBy(masterClock.CurrentTime)
            : playfield.EverythingJudgedBy(masterClock.CurrentTime);

        // The replay of a play with nothing left to judge, with its results; null when it was not recorded.
        private OrtrReplay? FinishRecording()
        {
            // A key still down counts as let go here. That changes nothing under the play's own rules any more, but R7 times
            // every release and would miss one that never comes.
            replayRecorder.RecordReleaseAll(InputTiming.MillisecondsToTicks(masterClock.CurrentTime));
            if (activeGameMode is VsrgGameMode lanes) return lanes.Finish(masterClock.CurrentTime, NowMs());
            // Nothing stays unjudged, whatever ended the play.
            playfield.MissUnjudged(masterClock.CurrentTime - playfield.JudgementOffsetMs);
            return replayRecorder.Finish(scoreProcessor, NowMs());
        }

        /// <summary>The button of the results: the play they show is saved once more (update thread).</summary>
        private void SavePlayAgain()
        {
            int generation = Volatile.Read(ref resultsGeneration);
            // Gone while a save is under way, so that a second press starts no other.
            if (playResult?.Unsaved is not { } play) return;
            MenuClick.Ask();
            if (TryUpdatePlayResult(generation, cur => cur with { Unsaved = null, SaveNotice = PlaySaveNotice.SavingAgain }))
                SaveFinishedPlay(play, generation);
        }

        private void ShowSavedReplay(string replayPath, int resultGeneration) => TryUpdatePlayResult(resultGeneration, cur => cur with
        {
            ReplayPath = replayPath,
            CanExport = true,
            CanWatchReplay = true
        });

        private void ShowSaved(int resultGeneration)
        {
            bool shown = TryUpdatePlayResult(resultGeneration, cur => cur with { Unsaved = null, SaveNotice = PlaySaveNotice.None });
            // The button to save again is gone, and the focus must not stay on it.
            if (shown && resultsControls.FocusedAction == PlayResult.SaveAgainAction) resultsControls.SetFocus(PlayResult.DoneAction);
        }

        // The play was not recorded, because nothing of it could be saved on this chart. Song select says it before the play.
        private void TellUnfitChart(BeatmapDifficulty diff, int resultGeneration)
        {
            if (diff.HasNoIdentity) TryUpdatePlayResult(resultGeneration, cur => cur with { SaveNotice = PlaySaveNotice.ChartUnfit });
        }

        private void TellUnsaved(FinishedPlay play, int resultGeneration)
        {
            var notice = play.Outcome switch
            {
                PlaySaveOutcome.ReplayUnsaved => PlaySaveNotice.ReplayUnsaved,
                PlaySaveOutcome.ScoreUnsaved => PlaySaveNotice.ScoreUnsaved,
                _ => PlaySaveNotice.PlayUnsaved
            };
            // A replay written at an earlier try can be gone by now.
            bool hasReplay = play.Written != null;
            bool shown = TryUpdatePlayResult(resultGeneration, cur => cur with
            {
                Unsaved = play,
                SaveNotice = notice,
                ReplayPath = play.Written?.RelativePath,
                CanExport = hasReplay,
                CanWatchReplay = hasReplay
            });
            if (shown) return;
            string lost = notice switch
            {
                PlaySaveNotice.ReplayUnsaved => Texts.Results.LastReplayLost(),
                PlaySaveNotice.ScoreUnsaved => Texts.Results.LastScoreLater(),
                _ => Texts.Results.LastPlayLost()
            };
            notificationOverlay.Post(Texts.Results.LastPlayTitle(), lost, ToastType.Warning, ToastMetrics.ActionDurationMs);
        }
    }
}
