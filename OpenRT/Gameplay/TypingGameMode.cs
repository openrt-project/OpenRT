using System;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Timing;
using Veldrid;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// Thin <see cref="IPlayfield"/> adapter over <see cref="PlayfieldDrawable"/> preserving Typing rendering and layout verbatim.
    /// </summary>
    internal sealed class TypingPlayfieldAdapter : IPlayfield
    {
        private readonly PlayfieldDrawable playfield;
        private double lastChartTimeMs;
        private bool hasLastChartTime;

        public TypingPlayfieldAdapter(PlayfieldDrawable playfield)
        {
            this.playfield = playfield ?? throw new ArgumentNullException(nameof(playfield));
        }

        public void LoadDifficulty(BeatmapDifficulty difficulty)
        {
            hasLastChartTime = false;
            playfield.LoadDifficulty(difficulty);
        }

        public void Update(double chartTimeMs)
        {
            double elapsed = hasLastChartTime ? Math.Max(0.0, chartTimeMs - lastChartTimeMs) : 0.0;
            lastChartTimeMs = chartTimeMs;
            hasLastChartTime = true;
            playfield.CurrentTrackTime = chartTimeMs;
            playfield.Update(chartTimeMs, elapsed);
        }

        public void UpdateLayout(int viewportWidth, int viewportHeight) =>
            playfield.UpdateLayout(new Vector2(viewportWidth, viewportHeight), Vector2.Zero);

        public void Draw(VeldridRenderer renderer, double chartTimeMs)
        {
            playfield.CurrentTrackTime = chartTimeMs;
            playfield.Draw(renderer);
        }
    }

    /// <summary>
    /// <see cref="IGameMode"/> coordinator for Typing mode, delegating directly to <see cref="PlayfieldDrawable"/>,
    /// <see cref="AutoplayEngine"/>, <see cref="ReplayRecorder"/>, and <see cref="ReplayPlayer"/> with zero behavioral change.
    /// </summary>
    public sealed class TypingGameMode : IGameMode
    {
        private readonly PlayfieldDrawable playfield;
        private readonly TypingPlayfieldAdapter playfieldAdapter;
        private readonly AutoplayEngine autoplay;
        private readonly ScoreProcessor scoreProcessor;
        private ReplayRecorder? replayRecorder;
        private ReplayPlayer? activeReplayPlayer;
        // The offsets of the session, which place the judged time of a recorded input at its stored tick.
        private int sessionRatePermille = InputTiming.RatePermilleScale;
        private long pressOffsetTicks;
        private long releaseOffsetTotalTicks;

        public TypingGameMode(
            PlayfieldDrawable playfield,
            AutoplayEngine autoplay,
            ScoreProcessor scoreProcessor,
            ReplayRecorder? replayRecorder = null)
        {
            this.playfield = playfield ?? throw new ArgumentNullException(nameof(playfield));
            this.autoplay = autoplay ?? throw new ArgumentNullException(nameof(autoplay));
            this.scoreProcessor = scoreProcessor ?? throw new ArgumentNullException(nameof(scoreProcessor));
            this.replayRecorder = replayRecorder;
            playfieldAdapter = new TypingPlayfieldAdapter(playfield);
        }

        public GameMode Mode => GameMode.Typing;
        public IPlayfield Playfield => playfieldAdapter;
        public PlayfieldDrawable InnerPlayfield => playfield;
        public AutoplayEngine Autoplay => autoplay;
        public bool IsAutoplay => autoplay.IsEnabled;
        public bool IsWatchingReplay => activeReplayPlayer != null;

        public void BeginSession(GameModeSessionConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(config.Difficulty);

            activeReplayPlayer = config.ReplayPlayer;
            replayRecorder = config.ReplayRecorder ?? replayRecorder;

            bool watchingReplay = activeReplayPlayer != null;
            bool isAuto = !watchingReplay && config.IsAutoplay;
            autoplay.IsEnabled = isAuto;
            playfield.ScoreHUD.IsAutoplay = isAuto;

            if (watchingReplay)
            {
                activeReplayPlayer!.Reset();
                scoreProcessor.SetReplayOverride(activeReplayPlayer.Windows, activeReplayPlayer.RatePermille, activeReplayPlayer.Replay.RhythmJudgeLevel, activeReplayPlayer.ReleaseWindows);
                playfield.ReplayHiddenOverride = activeReplayPlayer.HasHiddenMod;
                var replaying = activeReplayPlayer;
                playfield.ScoreHUD.ReplayBadge = new TextBuilt<string>(() => replaying.BadgeText);
                playfield.PlaybackRate = activeReplayPlayer.PlaybackRate;
                playfield.ReleaseOffsetMs = activeReplayPlayer.Replay.ReleaseOffsetMs * activeReplayPlayer.PlaybackRate;
            }
            else
            {
                scoreProcessor.ClearReplayOverride();
                playfield.ReplayHiddenOverride = null;
                playfield.ScoreHUD.ReplayBadgeText = null;
                scoreProcessor.RhythmJudgeLevel = config.TypingRulesetId == OrtrReplay.RulesetRhythmJudgeTyping ? config.RhythmJudgeLevel : null;
                scoreProcessor.OfficialRtMode = config.OfficialMode && scoreProcessor.RhythmJudgeLevel == null;
                scoreProcessor.SpeedScalesOd = config.OfficialSpeedScalesOd;
                scoreProcessor.OverallDifficulty = config.OdOverride ?? config.Difficulty.OverallDifficulty;
                scoreProcessor.MaxOverallDifficulty = config.OdOverride != null ? Mods.OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty;
                scoreProcessor.JudgeLevel = config.OfficialMode || scoreProcessor.RhythmJudgeLevel != null ? null : config.JudgeLevel;
                scoreProcessor.SpeedMultiplier = config.PlaybackRate;
                playfield.PlaybackRate = config.PlaybackRate;
                playfield.ReleaseOffsetMs = isAuto ? 0.0 : config.ReleaseOffsetMs * config.PlaybackRate;

                int permille = InputTiming.RateToPermille(config.PlaybackRate);
                sessionRatePermille = permille;
                pressOffsetTicks = InputTiming.PressOffsetTicks(config.AudioOffsetMs, permille);
                releaseOffsetTotalTicks = InputTiming.ReleaseOffsetTotalTicks(config.AudioOffsetMs, config.ReleaseOffsetMs, permille);
            }

            playfield.LoadDifficulty(config.Difficulty);
            autoplay.SetDifficulty(config.Difficulty);

            if (!watchingReplay && !isAuto && config.RecordReplay && replayRecorder != null)
            {
                // Rhythm Judge has no overall difficulty, so an OD override is not part of its replay.
                bool isRhythmJudge = scoreProcessor.RhythmJudgeLevel != null;
                TickJudgeWindows pressWindows = scoreProcessor.TickWindows;
                TickJudgeWindows? officialReleaseWindows = scoreProcessor.ActiveOfficialRtMode
                    ? OfficialRtRules.ScaleReleaseWindows(pressWindows)
                    : null;
                replayRecorder.Start(
                    config.Set,
                    config.Difficulty,
                    pressWindows,
                    config.PlaybackRate,
                    config.AudioOffsetMs,
                    config.VisualOffsetMs,
                    config.ReleaseOffsetMs,
                    activeModIds: config.ActiveModIds,
                    odOverride: isRhythmJudge ? null : config.OdOverride,
                    profileId: config.ProfileId,
                    storyboardVisualsEnabled: config.StoryboardVisualsEnabled,
                    isAutoplay: false,
                    playedAtUtc: config.PlayedAtUtc ?? DateTimeOffset.UtcNow,
                    rhythmJudgeLevel: scoreProcessor.RhythmJudgeLevel,
                    releaseWindows: officialReleaseWindows,
                    playerName: config.PlayerName);
            }
            else
            {
                replayRecorder?.Discard();
            }
        }

        /// <summary>Updates the active live session's audio offset ticks and playfield offsets. No-op during replay playback or autoplay.</summary>
        public void UpdateSessionAudioOffset(int audioOffsetMs, int releaseOffsetMs, int visualOffsetMs = 0)
        {
            if (activeReplayPlayer != null || IsAutoplay) return;
            int ratePermille = scoreProcessor.RatePermille > 0 ? scoreProcessor.RatePermille : sessionRatePermille;
            sessionRatePermille = ratePermille;
            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            pressOffsetTicks = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            releaseOffsetTotalTicks = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);
            playfield.JudgementOffsetMs = InputTiming.JudgementOffset(audioOffsetMs, rate);
            playfield.ReleaseOffsetMs = releaseOffsetMs * rate;
            playfield.RenderOffsetMs = InputTiming.RenderOffset(audioOffsetMs, visualOffsetMs, rate);
        }

        // An input of a recorded play is judged at the tick the replay stores, in whole ticks; without a recording at the times
        // given.
        private (double Judged, double Released) Times(long rawChartTicks, double judgedTimeMs, double releaseTimeMs, bool typed = false)
        {
            if (replayRecorder?.IsRecording != true)
                return (judgedTimeMs, releaseTimeMs);

            long stored = typed ? replayRecorder.JudgedTypingTicks(rawChartTicks) : replayRecorder.JudgedEventTicks(rawChartTicks);
            return (InputTiming.TicksToMilliseconds(stored - pressOffsetTicks), InputTiming.TicksToMilliseconds(stored - releaseOffsetTotalTicks));
        }

        public bool ToggleFreeTyping(long rawChartTicks, double judgedTimeMs)
        {
            judgedTimeMs = Times(rawChartTicks, judgedTimeMs, judgedTimeMs, typed: true).Judged;
            if (IsAutoplay || IsWatchingReplay || !playfield.ToggleFreeTyping(judgedTimeMs))
                return false;

            replayRecorder?.RecordFreeTypingToggle(rawChartTicks);
            return true;
        }

        public void HandleKeyDown(Key key, bool repeat, long rawChartTicks, double judgedTimeMs)
        {
            if (IsAutoplay || IsWatchingReplay)
                return;

            if (key is Key.BackSpace or Key.Delete && !repeat)
            {
                double typedAt = Times(rawChartTicks, judgedTimeMs, judgedTimeMs, typed: true).Judged;
                bool typingActive = playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(typedAt);
                playfield.HandleBackspace(typedAt);
                if (typingActive)
                    replayRecorder?.RecordTypingBackspace(rawChartTicks);
            }

            string keyName = MapKeyToPlayfieldString(key);
            if (!string.IsNullOrEmpty(keyName))
            {
                playfield.HandleKeyDown(keyName, Times(rawChartTicks, judgedTimeMs, judgedTimeMs).Judged);
                if (!repeat)
                    replayRecorder?.RecordKeyDown(keyName, rawChartTicks);
            }
        }

        public void HandleKeyUp(Key key, long rawChartTicks, double judgedTimeMs, double releaseTimeMs)
        {
            if (IsAutoplay || IsWatchingReplay)
                return;

            string keyName = MapKeyToPlayfieldString(key);
            if (!string.IsNullOrEmpty(keyName))
            {
                var (judged, released) = Times(rawChartTicks, judgedTimeMs, releaseTimeMs);
                playfield.HandleKeyUp(keyName, judged, released);
                replayRecorder?.RecordKeyUp(keyName, rawChartTicks);
            }
        }

        public void HandleText(char character, long rawChartTicks, double judgedTimeMs)
        {
            if (IsAutoplay || IsWatchingReplay)
                return;

            judgedTimeMs = Times(rawChartTicks, judgedTimeMs, judgedTimeMs, typed: true).Judged;
            bool typingActive = playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(judgedTimeMs);
            playfield.HandleText(character, judgedTimeMs);
            if (typingActive)
                replayRecorder?.RecordTypingChar(rawChartTicks, character);
        }

        public void HandleReleaseAll(long rawChartTicks, double judgedTimeMs, double releaseTimeMs)
        {
            if (IsWatchingReplay)
                return;

            var (judged, released) = Times(rawChartTicks, judgedTimeMs, releaseTimeMs);
            playfield.ReleaseAllKeys(judged, released);
            if (replayRecorder?.IsRecording == true)
                replayRecorder.RecordReleaseAll(rawChartTicks);
        }

        public void Update(double chartTimeMs, double elapsedFrameTimeMs)
        {
            playfield.CurrentTrackTime = chartTimeMs;
            if (activeReplayPlayer != null)
                activeReplayPlayer.AdvanceTo(chartTimeMs, playfield);
            else
                autoplay.UpdateTyping(chartTimeMs);

            playfield.Update(chartTimeMs, elapsedFrameTimeMs);

            if (activeReplayPlayer == null)
                autoplay.Update(chartTimeMs);
        }

        public void Pause(long rawChartTicks, double judgedTimeMs, double wallClockMs)
        {
            if (IsWatchingReplay)
                return;

            // The clock does not go back into a pause, so its tick is stored as it is.
            if (replayRecorder?.IsRecording == true)
                judgedTimeMs = InputTiming.TicksToMilliseconds(rawChartTicks - pressOffsetTicks);
            playfield.PauseHolds(judgedTimeMs);
            replayRecorder?.BeginPause(rawChartTicks, wallClockMs);
        }

        public void Resume(double wallClockMs)
        {
            if (IsWatchingReplay)
                return;

            playfield.ResumeHolds();
            replayRecorder?.EndPause(wallClockMs);
        }

        public OrtrReplay? Finish(double chartTimeMs, double wallClockMs)
        {
            if (activeReplayPlayer != null)
                activeReplayPlayer.FlushRemaining(playfield);

            playfield.MissUnjudged(chartTimeMs - playfield.JudgementOffsetMs);

            if (activeReplayPlayer != null || autoplay.IsEnabled || replayRecorder?.IsRecording != true)
            {
                replayRecorder?.Discard();
                return null;
            }

            return replayRecorder.Finish(scoreProcessor, wallClockMs);
        }

        public void Draw(VeldridRenderer renderer, double chartTimeMs) =>
            playfield.Draw(renderer);

        public void Flush()
        {
            activeReplayPlayer = null;
            replayRecorder?.Discard();
            playfield.Flush();
        }

        /// <summary>Maps a Veldrid key code to the playfield key string used by Typing mode.</summary>
        public static string MapKeyToPlayfieldString(Key key) => key switch
        {
            Key.Space => "SPACE",
            >= Key.A and <= Key.Z => key.ToString().ToUpperInvariant(),
            >= Key.Number0 and <= Key.Number9 => ((char)('0' + (key - Key.Number0))).ToString(),
            >= Key.Keypad0 and <= Key.Keypad9 => ((char)('0' + (key - Key.Keypad0))).ToString(),
            Key.Semicolon => ";",
            Key.Comma => ",",
            Key.Period => ".",
            Key.Slash => "/",
            Key.BackSlash => "\\",
            Key.Minus => "-",
            Key.Plus => "+",
            _ => key.ToString().ToUpperInvariant()
        };
    }
}
