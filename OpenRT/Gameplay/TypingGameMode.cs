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
                scoreProcessor.SetReplayOverride(activeReplayPlayer.Windows, activeReplayPlayer.RatePermille);
                playfield.ReplayHiddenOverride = activeReplayPlayer.HasHiddenMod;
                playfield.ScoreHUD.ReplayBadgeText = activeReplayPlayer.BadgeText;
                playfield.PlaybackRate = activeReplayPlayer.PlaybackRate;
            }
            else
            {
                scoreProcessor.ClearReplayOverride();
                playfield.ReplayHiddenOverride = null;
                playfield.ScoreHUD.ReplayBadgeText = null;
                scoreProcessor.OverallDifficulty = config.OdOverride ?? config.Difficulty.OverallDifficulty;
                scoreProcessor.MaxOverallDifficulty = config.OdOverride != null ? Mods.OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty;
                scoreProcessor.JudgeLevel = config.OfficialMode ? null : config.JudgeLevel;
                scoreProcessor.SpeedMultiplier = config.PlaybackRate;
                playfield.PlaybackRate = config.PlaybackRate;
            }

            playfield.LoadDifficulty(config.Difficulty);
            autoplay.SetDifficulty(config.Difficulty);

            if (!watchingReplay && !isAuto && config.RecordReplay && replayRecorder != null)
            {
                replayRecorder.Start(
                    config.Set,
                    config.Difficulty,
                    scoreProcessor.TickWindows,
                    config.PlaybackRate,
                    config.AudioOffsetMs,
                    config.VisualOffsetMs,
                    config.ReleaseOffsetMs,
                    activeModIds: config.ActiveModIds,
                    odOverride: config.OdOverride,
                    playerName: config.PlayerName,
                    storyboardVisualsEnabled: config.StoryboardVisualsEnabled,
                    isAutoplay: false,
                    playedAtUtc: config.PlayedAtUtc ?? DateTimeOffset.UtcNow);
            }
            else
            {
                replayRecorder?.Discard();
            }
        }

        public bool ToggleFreeTyping(long rawChartTicks, double judgedTimeMs)
        {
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
                bool typingActive = playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(judgedTimeMs);
                playfield.HandleBackspace(judgedTimeMs);
                if (typingActive)
                    replayRecorder?.RecordTypingBackspace(rawChartTicks);
            }

            string keyName = MapKeyToPlayfieldString(key);
            if (!string.IsNullOrEmpty(keyName))
            {
                playfield.HandleKeyDown(keyName, judgedTimeMs);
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
                playfield.HandleKeyUp(keyName, judgedTimeMs, releaseTimeMs);
                replayRecorder?.RecordKeyUp(keyName, rawChartTicks);
            }
        }

        public void HandleText(char character, long rawChartTicks, double judgedTimeMs)
        {
            if (IsAutoplay || IsWatchingReplay)
                return;

            bool typingActive = playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(judgedTimeMs);
            playfield.HandleText(character, judgedTimeMs);
            if (typingActive)
                replayRecorder?.RecordTypingChar(rawChartTicks, character);
        }

        public void HandleReleaseAll(long rawChartTicks, double judgedTimeMs, double releaseTimeMs)
        {
            if (IsWatchingReplay)
                return;

            playfield.ReleaseAllKeys(judgedTimeMs, releaseTimeMs);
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
