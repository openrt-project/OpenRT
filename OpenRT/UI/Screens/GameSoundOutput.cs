using System;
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
        // How long a menu waits for an output that stopped before it says that there is none.
        private const double OutputNoticeDelayMs = 500.0;

        // The keys of the sounds LoadDefaultSounds loads.
        private static readonly string[] DefaultSounds = ["hitsound", "typesound", "correctsound", "combobreak", "buttonsound"];

        // Whether there was nothing that takes sound at the last look.
        private bool noOutput;
        // The output stopped and the player has not been told.
        private bool outputLossUntold;
        private double outputNoticeDueMs;
        // How often an output has come back, and that count when the load of the newest preview began.
        private int outputReturns;
        private int previewOutputReturns;
        // The play began while its music could not be opened for want of an output.
        private bool musicOwed;

        // A play's clock goes on without the music for as long as nothing takes sound.
        private SongClock NewSongClock(AudioTrack? track, double rate) =>
            new(track, rate, withoutSound: () => !audioManager.HasOutput);

        /// <summary>
        /// Follows the sound output, each tick. A play whose output stops, as when headphones are pulled out, is paused with
        /// the reason, so that nothing is judged while the player hears nothing; resumed without an output, it goes on in
        /// silence. Elsewhere a notice says that there is no output. A device is opened and started in the background, so
        /// nothing here waits for one.
        /// </summary>
        private void WatchSoundOutput(double nowMs)
        {
            // A play that is over only waits for its results.
            bool playing = currentScreen == ScreenState.Gameplay && double.IsNaN(resultsDueMs);
            // No sound sets in under a play that goes on without it.
            if (audioManager.FollowOutput(join: !playing || paused)) outputLossUntold = true;

            bool gone = !audioManager.HasOutput;
            if (gone != noOutput)
            {
                noOutput = gone;
                if (gone)
                {
                    outputLossUntold = true;
                    // An output that stops can be back in a moment, which one that was missing at the start is not.
                    outputNoticeDueMs = audioManager.IsInitialized ? nowMs + OutputNoticeDelayMs : nowMs;
                }
                else
                {
                    UseReturnedOutput();
                }
            }

            // A retry falling black has left its play behind, so the new one is told.
            if (outputLossUntold && !retryPending && !retryVerifying)
            {
                if (playing)
                {
                    outputLossUntold = false;
                    HoldPlay(PauseCause.SoundStopped);
                }
                else if (!gone)
                {
                    outputLossUntold = false;
                }
                else if (nowMs >= outputNoticeDueMs)
                {
                    outputLossUntold = false;
                    notificationOverlay.Post(Texts.Messages.SoundNoticeTitle(), Texts.Messages.SoundOutputMissing(), ToastType.Warning);
                }
            }

            // Only once the play stands still, whose music is held for the attempt.
            if (!playing || paused) audioManager.RestoreOutput(nowMs);
            if (paused) pauseMenu.ShowOutput(!gone);
        }

        // Loads what could not be loaded without an output. What was loaded before it stopped is still there.
        private void UseReturnedOutput()
        {
            outputReturns++;
            // An output that comes and goes brings no sound that is there already.
            if (!Array.TrueForAll(DefaultSounds, audioManager.HasSample)) LoadDefaultSounds();
            chartSoundLoader?.RetryFailed();
            // The first mix is number 1, so this lets one that could not be opened be opened again.
            if (soundsTrack == null) soundsTrackVersion = 0;
            OpenMissingPreview();
        }

        // Asks once more for the music of the song selected in song select, when it has none.
        private void OpenMissingPreview()
        {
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
            if ((diff.PlaysNoMusic ? OpenSoundMix() : audioManager.LoadMusic(set, diff)) is not { } track) return;
            track.SetRate(clock.Rate, activeReplayPlayer?.PreservesPitch ?? modManager.PreservesPitch());
            currentTrack = track;
            currentTrackSetKey = set.SetKey;
            currentTrackSongKey = set.SongKeyOf(diff);
            clock.Attach(track);
        }
    }
}
