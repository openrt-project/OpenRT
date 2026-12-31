using System.Collections.Generic;
using System.Threading;
using OpenRT.Input;
using OpenRT.UI.Screens;

namespace OpenRT
{
    // "Try again": the request, the screen change around the new start, and the input meanwhile.
    public partial class Game
    {
        // Update thread drives it, draw thread reads it.
        private readonly RetryTransition retry = new();
        // The screen is falling black and the play has not been started again yet (update thread).
        private bool retryPending;
        // The screen has fallen black and a just-in-time song check is running before the retry starts (update thread).
        private bool retryVerifying;
        // The input that arrived while the screen fell is being handed to the new play (update thread).
        private bool deliveringHeldInput;
        // Input from before the new play counts as given at its start.
        private double inputFloorMs = double.NegativeInfinity;
        // How black the hold meter has made the frame being drawn (draw thread).
        private float heldBlack;
        // Where the change stood when the frame being drawn was begun (draw thread).
        private RetryState retryAtFrameStart;
        // When the results' fade was stopped by a retry; the draw thread reads it.
        private double resultsStillMs = double.NegativeInfinity;
        // Input that was behind the retry press in its tick, which waits for the new play as the later input does.
        private readonly List<TimestampedKeyEvent> heldBackKeys = new();
        private readonly List<TimestampedTextEvent> heldBackCharacters = new();
        private readonly List<TimestampedMouseEvent> heldBackPointer = new();
        private readonly List<TimestampedScrollEvent> heldBackScrolls = new();
        // The window lost focus, so input still waiting will never be followed by its releases (update thread).
        private bool releaseAfterHeldInput;

        /// <summary>
        /// Asks for the chart to be played again (update thread): the play on screen stands still while the screen goes black,
        /// and <see cref="RetryPlay"/> follows in full black. Asking again meanwhile changes nothing.
        /// </summary>
        /// <param name="fromHold">The held retry key has already darkened the screen.</param>
        private void RequestRetry(bool fromHold = false)
        {
            if (retryPending || retryVerifying || currentBeatmapSet == null || currentDifficulty == null) return;
            if (viewingSyntheticChart && activeReplayPlayer == null) return;
            MenuClick.Ask();
            CancelPendingStart();
            retryPending = true;
            CancelPendingReplayLoad();
            // Before the screen starts to fall, so that no frame shows the results getting lighter under it.
            Volatile.Write(ref resultsStillMs, NowMs());
            leadIn?.Pause();
            chartSoundLoader?.StopAll();
            long now = HoldClockMs(NowMs());
            if (fromHold) retry.Fall(now, RetryTransition.FallFromHoldMs, HoldMeterView.RetryDimAtFull);
            else retry.Fall(now, RetryTransition.FallMs, 0f);
        }

        // Starts the play again once the screen is black (update thread, each tick while a retry is pending).
        private void UpdateRetry()
        {
            if (!retry.HasFallen(HoldClockMs(NowMs()))) return;
            retryPending = false;
            if (BeginRetryPlay(out bool hadMusic))
            {
                retryVerifying = true;
                return;
            }
            CompleteRetryTransition(hadMusic);
        }

        private void CompleteRetryTransition(bool hadMusic)
        {
            // Music that was there and cannot be opened any more, whatever the retry came from. The play would otherwise start
            // as one of a chart without music. A mix of sounds is only made later. Without an output no music opens, whatever its
            // file is like, and the play goes on in silence.
            if (currentScreen == ScreenState.Gameplay && hadMusic && currentTrack == null && audioManager.HasOutput && currentDifficulty is { PlaysNoMusic: false })
                HoldPlay(PauseCause.MusicLost);
            // A chart that can no longer be read has gone back to song select, which what was meant for the play must not reach.
            if (currentScreen != ScreenState.Gameplay)
            {
                CancelRetry();
                DiscardWaitingInput();
                return;
            }
            // A dropped settings file opens the page while the screen falls, and the new play must not run under it.
            if (settingsOpen || settingsSidebarOpen) PauseForSettings();
            retry.Changed(RetryTransition.RiseMsFor(skinManager.RetryDelayMs.Value), waiting: awaitingSounds);
            inputFloorMs = NowMs();
            deliveringHeldInput = true;
        }

        // Puts input held back in an earlier tick before what has arrived since.
        private static void TakeHeldBack<T>(List<T> arrived, List<T> heldBack)
        {
            arrived.InsertRange(0, heldBack);
            heldBack.Clear();
        }

        // Once an input of a tick has asked for a retry, the ones behind it wait for the new play.
        private bool HoldBack<T>(List<T> arrived, int from, List<T> heldBack)
        {
            if (!retryPending && !retryVerifying) return false;
            heldBack.AddRange(arrived.GetRange(from, arrived.Count - from));
            return true;
        }

        // The end of a tick's input (update thread).
        private void FinishInput(double frameStampMs)
        {
            if (retryPending || retryVerifying) return;
            if (deliveringHeldInput && releaseAfterHeldInput)
            {
                ReleaseKeysOnFocusLoss();
                playHolds.ReleaseAll(HoldClockMs(frameStampMs));
            }
            deliveringHeldInput = false;
            releaseAfterHeldInput = false;
        }

        private void DiscardWaitingInput()
        {
            inputQueue.DequeueText(typedCharacters);
            inputQueue.DequeueAll(keyEventBuffer, mouseEventBuffer, scrollEventBuffer);
            heldBackKeys.Clear();
            heldBackCharacters.Clear();
            heldBackPointer.Clear();
            heldBackScrolls.Clear();
        }

        // Forgets a retry on its way and its screen change, for a play that starts or ends by other means.
        private void CancelRetry()
        {
            retryPending = false;
            retryVerifying = false;
            retry.Clear();
        }

        // The black of a play that waits for its sounds, under what lies over the play.
        private void DrawRetryUnderOverlays()
        {
            var paint = RetryLook.Of(retry.Peek(HoldClockMs(NowMs())));
            if (!paint.UnderOverlays) return;
            DrawDarkening(paint.Black);
            DrawSoundWait(skinManager.CurrentSkin.Value);
        }

        // Before a frame picks its screen (draw thread).
        private void BeginRetryFrame() => retryAtFrameStart = retry.Peek(HoldClockMs(NowMs()));

        // Every other black of a retry lies over the whole screen. What the hold meter darkened already counts towards it.
        private void DrawRetryOverAll()
        {
            float black = RetryLook.OverAll(retryAtFrameStart, retry.Frame(HoldClockMs(NowMs())));
            float already = heldBlack;
            heldBlack = 0f;
            if (black <= already) return;
            DrawDarkening((black - already) / (1f - already));
        }
    }
}
