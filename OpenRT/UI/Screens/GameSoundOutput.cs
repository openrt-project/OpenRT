using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Timing;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // The game's side of a sound output that goes away, comes back, or was not there when the game started (update thread).
    public partial class Game
    {
        // Whether there was nothing that takes sound at the last look.
        private bool noOutput;
        // The output stopped and the player has not been told.
        private bool outputLossUntold;
        // The play began while its music could not be opened for want of an output.
        private bool musicOwed;

        // A play's clock goes on without the music for as long as nothing takes sound.
        private SongClock NewSongClock(AudioTrack? track, double rate) =>
            new(track, rate, withoutSound: () => !audioManager.HasOutput);

        /// <summary>
        /// Follows the sound output, each tick. A play whose output stops, as when headphones are pulled out, is paused with
        /// the reason, so that nothing is judged while the player hears nothing; resumed without an output, it goes on in
        /// silence. Elsewhere a notice says that there is no output.
        /// </summary>
        private void WatchSoundOutput(double nowMs)
        {
            // A play that is over only waits for its results.
            bool playing = currentScreen == ScreenState.Gameplay && double.IsNaN(resultsDueMs);
            // Opening an output can take a moment, which a play that goes on without one must not stand still for.
            if (audioManager.RestoreOutput(nowMs, keepTrying: !playing || paused)) outputLossUntold = true;

            bool gone = !audioManager.HasOutput;
            if (gone != noOutput)
            {
                noOutput = gone;
                if (gone) outputLossUntold = true;
                else UseReturnedOutput();
            }

            // A retry falling black has left its play behind, so the new one is told.
            if (outputLossUntold && !retryPending)
            {
                outputLossUntold = false;
                if (playing) HoldPlay(PauseCause.SoundStopped);
                else if (gone) notificationOverlay.Post(Texts.Messages.SoundNoticeTitle(), Texts.Messages.SoundOutputMissing(), ToastType.Warning);
            }
            if (paused) pauseMenu.ShowOutput(!gone);
        }

        // Loads what could not be loaded without an output. What was loaded before it stopped is still there.
        private void UseReturnedOutput()
        {
            LoadDefaultSounds();
            chartSoundLoader?.RetryFailed();
            if (currentScreen == ScreenState.SongSelect && currentTrack == null && !SelectionPending
                && musicPlayer?.IsListening != true && currentBeatmapSet is { } set && currentDifficulty is { } diff)
            {
                RequestPreview(set, diff);
            }
        }

        // Gives a play that began without an output its music, once there is one, as the play goes on.
        private void OpenOwedMusic()
        {
            if (!musicOwed || currentTrack != null || !audioManager.HasOutput || songClock is not { } clock
                || currentBeatmapSet is not { } set || currentDifficulty is not { } diff)
            {
                return;
            }
            // The mix of a chart made of sounds is still being made; the next pause takes it up.
            if (diff.PlaysNoMusic && !ChartSounds.IsReady) return;
            musicOwed = false;
            if ((diff.PlaysNoMusic ? OpenSoundMix() : audioManager.LoadMusic(set)) is not { } track) return;
            track.SetRate(clock.Rate, activeReplayPlayer?.PreservesPitch ?? modManager.PreservesPitch());
            currentTrack = track;
            currentTrackSetKey = set.SetKey;
            clock.Attach(track);
        }
    }
}
