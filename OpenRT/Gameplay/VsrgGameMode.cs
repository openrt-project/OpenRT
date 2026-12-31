using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// <see cref="IGameMode"/> coordinator for vertical-scrolling rhythm game (VSRG) charts.
    /// Owns <see cref="VsrgPlayfieldDrawable"/>, <see cref="IVsrgJudgeSession"/>, <see cref="VsrgChartTransforms"/>,
    /// <see cref="VsrgKeybindMap"/> (including dual-key scratch), <see cref="VsrgAutoplayEngine"/>,
    /// <see cref="ReplayRecorder"/>, and <see cref="ReplayPlayer"/>, feeding judged events into
    /// <see cref="ScoreProcessor"/> / <see cref="ScoreHUDDrawable"/> / <see cref="URBarDrawable"/> / <see cref="PlayResult"/>.
    /// </summary>
    public sealed class VsrgGameMode : IGameMode
    {
        private readonly SkinManager skinManager;
        private readonly ISamplePlayer audioManager;
        private readonly ScoreProcessor scoreProcessor;
        private readonly VsrgPlayfieldDrawable playfield;
        private readonly ComboBreakSound comboBreakSound = new();

        private HashSet<Key>[] heldKeysByColumn = Array.Empty<HashSet<Key>>();
        private Key?[] activeOwnerKeyByColumn = Array.Empty<Key?>();

        private BeatmapDifficulty? sourceDifficulty;
        private BeatmapDifficulty? activeDifficulty;
        private IVsrgRuleset? activeRuleset;
        private IVsrgJudgeSession? judgeSession;
        private VsrgJudgeConfig? activeConfig;
        private TickJudgeWindows activeWindows;
        private TickJudgeWindows activeReleaseWindows;
        private VsrgKeybindMap? keybindMap;
        private VsrgAutoplayEngine? autoplayEngine;
        private ReplayRecorder? replayRecorder;
        private ReplayPlayer? activeReplayPlayer;
        private VsrgJudgeSummary? lastSummary;

        private bool isAutoplay;
        private bool isPaused;
        // The audio offset the session was started with, which the visual offset is added to.
        private int sessionAudioOffsetMs;
        private long pausedAtTicks;
        private int syncedEventCount;
        private int lastKnownCombo;
        // Set for a chart that plays its own sounds, whose notes leave the skin's hit sound out.
        private bool playsNoteSounds;
        // Which sound a press makes; null unless the player's own presses are heard as the chart's sounds.
        private NoteSounds? noteSounds;

        /// <summary>Where the note sounds of a live play go; while it is null, presses make none.</summary>
        public INoteSoundOutput? NoteSoundOutput { get; set; }

        public VsrgGameMode(SkinManager skinManager, ISamplePlayer audioManager, ScoreProcessor scoreProcessor)
        {
            this.skinManager = skinManager ?? throw new ArgumentNullException(nameof(skinManager));
            this.audioManager = audioManager ?? throw new ArgumentNullException(nameof(audioManager));
            this.scoreProcessor = scoreProcessor ?? throw new ArgumentNullException(nameof(scoreProcessor));
            playfield = new VsrgPlayfieldDrawable(skinManager, scoreProcessor);
        }

        public GameMode Mode => GameMode.Vsrg;
        public IPlayfield Playfield => playfield;
        public VsrgPlayfieldDrawable VsrgPlayfield => playfield;
        public BeatmapDifficulty? SourceDifficulty => sourceDifficulty;
        public BeatmapDifficulty? ActiveDifficulty => activeDifficulty;

        /// <summary>The keymode the session is played or watched in.</summary>
        public KeymodeKey Keymode { get; private set; } = KeymodeKey.Vsrg(4);

        /// <summary>The keymode a lane replay was played in; null for a replay without lanes.</summary>
        public static KeymodeKey? KeymodeOf(OrtrReplay replay) =>
            replay.IsVsrgRuleset && replay.KeyCount is int lanes && FormatKeys.IsValidVsrgKeyCount(lanes)
                ? KeymodeKey.OfPlay(GameMode.Vsrg, lanes, replay.ScratchMask ?? 0UL, replay.Halves ?? 0)
                : null;

        // A watched replay is shown as it was played; a play, in the keymode asked for when the chart can be played in it.
        private KeymodeKey LayoutOfSession(GameModeSessionConfig config, bool watchingReplay)
        {
            var own = sourceDifficulty!.Keymode;
            var asked = watchingReplay ? KeymodeOf(activeReplayPlayer!.Replay) : config.Keymode;
            return asked is KeymodeKey keymode && keymode.IsInterchangeableWith(own) ? keymode : own;
        }
        public IVsrgRuleset? ActiveRuleset => activeRuleset;
        public IVsrgJudgeSession? JudgeSession => judgeSession;
        public VsrgJudgeConfig? ActiveConfig => activeConfig;
        public TickJudgeWindows ActiveWindows => activeWindows;
        public VsrgKeybindMap? KeybindMap => keybindMap;
        public bool IsAutoplay => isAutoplay;
        public bool IsWatchingReplay => activeReplayPlayer != null;
        public bool IsPaused => isPaused;

        /// <summary>Returns the latest authoritative <see cref="VsrgJudgeSummary"/> for the active session, or null if idle.</summary>
        public VsrgJudgeSummary? GetCurrentSummary() =>
            judgeSession?.GetCurrentSummary() ?? lastSummary;

        public void BeginSession(GameModeSessionConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            ArgumentNullException.ThrowIfNull(config.Difficulty);

            Flush();

            activeReplayPlayer = config.ReplayPlayer;
            replayRecorder = config.ReplayRecorder;
            bool watchingReplay = activeReplayPlayer != null;
            isAutoplay = !watchingReplay && config.IsAutoplay;
            isPaused = false;

            ulong rulesetId = watchingReplay ? activeReplayPlayer!.Ruleset : config.VsrgRulesetId;
            if (!VsrgRulesetRegistry.TryGet(rulesetId, out var ruleset))
            {
                throw new NotSupportedException(
                    $"ERR_VSRG_RULESET_UNSUPPORTED: VSRG ruleset {rulesetId} is not registered.");
            }
            activeRuleset = ruleset;

            sourceDifficulty = config.Difficulty;
            VsrgTransformOptions? transformOptions = null;
            if (config.VsrgModFlags != VsrgModFlags.None)
            {
                transformOptions = VsrgTransformOptions.FromFlags(
                    config.VsrgModFlags,
                    config.RandomSeed,
                    config.ShuffleScratch);
            }
            else if (watchingReplay && VsrgChartTransforms.TryParseFromMods(activeReplayPlayer!.Replay.Mods, out var replayTransform))
            {
                transformOptions = replayTransform;
            }

            var layout = LayoutOfSession(config, watchingReplay);
            activeDifficulty = transformOptions != null
                ? VsrgChartTransforms.Apply(sourceDifficulty, transformOptions,
                    // A replay's lanes were moved around the scratches it stores, as judging it again moves them.
                    watchingReplay ? activeReplayPlayer!.Replay.ScratchMask ?? 0UL : layout.ScratchMask)
                : sourceDifficulty;
            Keymode = layout;

            int keyCount = activeDifficulty.KeyCount;
            ulong scratchMask = layout.ScratchMask;
            if (!FormatKeys.IsValidVsrgKeyCount(keyCount))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(config),
                    keyCount,
                    $"ERR_VSRG_SESSION_INVALID_KEYCOUNT: VSRG chart KeyCount must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}, got {keyCount}.");
            }

            keybindMap = config.KeybindMap ?? VsrgKeybindMap.CreateDefault(keyCount, scratchMask, config.VsrgScratchSide);
            keybindMap.ScratchSide = config.VsrgScratchSide;

            heldKeysByColumn = new HashSet<Key>[keyCount];
            activeOwnerKeyByColumn = new Key?[keyCount];
            for (int c = 0; c < keyCount; c++)
                heldKeysByColumn[c] = new HashSet<Key>();

            int ratePermille = watchingReplay
                ? activeReplayPlayer!.RatePermille
                : InputTiming.RateToPermille(config.PlaybackRate);
            double effectiveRate = ratePermille / (double)InputTiming.RatePermilleScale;

            int effectiveAudioOffsetMs = watchingReplay ? (int)activeReplayPlayer!.Replay.AudioOffsetMs : config.AudioOffsetMs;
            int effectiveVisualOffsetMs = watchingReplay ? (int)activeReplayPlayer!.Replay.VisualOffsetMs : config.VisualOffsetMs;
            int effectiveReleaseOffsetMs = watchingReplay ? (int)activeReplayPlayer!.Replay.ReleaseOffsetMs : config.ReleaseOffsetMs;
            bool offsetsApply = watchingReplay || !isAutoplay;

            long pressOffsetTicks = offsetsApply ? InputTiming.PressOffsetTicks(effectiveAudioOffsetMs, ratePermille) : 0L;
            long releaseOffsetTicks = offsetsApply ? checked((long)effectiveReleaseOffsetMs * ratePermille * 10L) : 0L;

            double effectiveOd = config.OdOverride ?? activeDifficulty.OverallDifficulty;
            int effectiveJudgeLevel;
            double effectiveWindowScale;
            if (watchingReplay)
            {
                (effectiveJudgeLevel, effectiveWindowScale) = OrtrPackage.ResolveVsrgJudgeAndScale(
                    rulesetId,
                    activeReplayPlayer!.Replay.WindowsTicks,
                    keyCount,
                    scratchMask,
                    ratePermille,
                    effectiveOd,
                    judgeLevelOverride: null);
            }
            else
            {
                effectiveJudgeLevel = JudgeLevels.Clamp(config.JudgeLevel);
                effectiveWindowScale = config.WindowScale;
            }

            activeConfig = new VsrgJudgeConfig(
                keyCount,
                scratchMask,
                ratePermille,
                effectiveOd,
                effectiveJudgeLevel,
                effectiveWindowScale,
                pressOffsetTicks,
                releaseOffsetTicks)
            {
                RhythmJudgeLevel = watchingReplay
                    ? activeReplayPlayer!.Replay.RhythmJudgeLevel ?? RhythmJudgeRules.DefaultLevel
                    : config.RhythmJudgeLevel
            };
            activeConfig.Validate();

            var noteEntries = new VsrgNoteEntry[activeDifficulty.Notes.Count];
            for (int i = 0; i < activeDifficulty.Notes.Count; i++)
            {
                HitNote n = activeDifficulty.Notes[i];
                noteEntries[i] = new VsrgNoteEntry(i, n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks, n.JudgingRank);
            }

            if (watchingReplay && activeReplayPlayer!.Replay.WindowsTicks is { Length: 6 } storedWt)
            {
                activeWindows = new TickJudgeWindows(storedWt[0], storedWt[1], storedWt[2], storedWt[3], storedWt[4], storedWt[5]);
                activeWindows.Validate();
            }
            else
            {
                activeWindows = ruleset.WindowsFor(activeConfig);
            }
            if (watchingReplay && activeReplayPlayer!.Replay.ReleaseWindowsTicks is { Length: 6 } storedRt)
            {
                activeReleaseWindows = new TickJudgeWindows(storedRt[0], storedRt[1], storedRt[2], storedRt[3], storedRt[4], storedRt[5]);
                activeReleaseWindows.Validate();
            }
            else
            {
                activeReleaseWindows = ruleset.ReleaseWindowsFor(activeConfig);
            }
            judgeSession = ruleset.CreateSession(noteEntries, activeConfig, activeWindows, activeReleaseWindows);

            scoreProcessor.Reset();
            // A lane play gives the score processor its Rhythm Judge level with the replay override below, never as the typing level.
            scoreProcessor.RhythmJudgeLevel = null;
            scoreProcessor.SpeedMultiplier = effectiveRate;
            scoreProcessor.OverallDifficulty = effectiveOd;
            scoreProcessor.MaxOverallDifficulty = config.OdOverride != null ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty;
            scoreProcessor.JudgeLevel = rulesetId == OrtrReplay.RulesetVsrgContinuous ? effectiveJudgeLevel : null;
            // A live Rhythm Judge play takes the override too: it gives the score processor the session's windows and level.
            bool isRhythmJudge = rulesetId == OrtrReplay.RulesetRhythmJudgeLanes;
            if (watchingReplay || isRhythmJudge)
                scoreProcessor.SetReplayOverride(activeWindows, ratePermille, isRhythmJudge ? activeConfig.RhythmJudgeLevel : null, activeReleaseWindows);
            else
                scoreProcessor.ClearReplayOverride();

            playfield.Upscroll = config.VsrgUpscroll;
            playfield.ScratchSide = config.VsrgScratchSide;
            playfield.ScrollPixelsPerSecond = config.VsrgScrollPixelsPerSecond;
            playfield.PlayerReceptorPosition = config.VsrgReceptorPosition;
            playfield.SplitPlayfield = config.VsrgSplitPlayfield;
            playfield.PlaybackRate = effectiveRate;
            sessionAudioOffsetMs = effectiveAudioOffsetMs;
            playfield.JudgementOffsetMs = offsetsApply ? InputTiming.JudgementOffset(effectiveAudioOffsetMs, effectiveRate) : 0.0;
            playfield.RenderOffsetMs = offsetsApply ? InputTiming.RenderOffset(effectiveAudioOffsetMs, effectiveVisualOffsetMs, effectiveRate) : 0.0;
            playfield.ScoreHUD.IsAutoplay = isAutoplay;
            playfield.ScoreHUD.ReplayBadge = activeReplayPlayer is { } replaying ? new TextBuilt<string>(() => replaying.BadgeText) : null;
            playfield.LoadDifficulty(activeDifficulty, layout);
            playfield.AttachSession(judgeSession);

            syncedEventCount = 0;
            lastKnownCombo = 0;
            lastSummary = judgeSession.GetCurrentSummary();
            playfield.UpdateSummary(lastSummary);

            playsNoteSounds = NoteSounds.PlaysNoteSounds(activeDifficulty);
            // Autoplay and replays have their note sounds in the music, placed exactly, so their presses add none.
            noteSounds = playsNoteSounds && !watchingReplay && !isAutoplay ? new NoteSounds(activeDifficulty, keyCount, ratePermille) : null;

            if (watchingReplay)
            {
                activeReplayPlayer!.Reset();
                autoplayEngine = null;
                replayRecorder?.Discard();
            }
            else if (isAutoplay)
            {
                autoplayEngine = new VsrgAutoplayEngine(activeDifficulty.Notes, ratePermille: ratePermille);
                replayRecorder?.Discard();
            }
            else
            {
                autoplayEngine = null;
                if (config.RecordReplay && replayRecorder != null)
                {
                    int? recordedRandomSeed = (config.VsrgModFlags & VsrgModFlags.Random) != 0 ? config.RandomSeed : null;
                    replayRecorder.Start(
                        config.Set,
                        sourceDifficulty,
                        ruleset.RulesetId,
                        keyCount,
                        scratchMask,
                        activeWindows,
                        effectiveRate,
                        effectiveAudioOffsetMs,
                        effectiveVisualOffsetMs,
                        effectiveReleaseOffsetMs,
                        activeModIds: config.ActiveModIds,
                        odOverride: config.OdOverride,
                        profileId: config.ProfileId,
                        storyboardVisualsEnabled: config.StoryboardVisualsEnabled,
                        isAutoplay: false,
                        playedAtUtc: config.PlayedAtUtc ?? DateTimeOffset.UtcNow,
                        randomSeed: recordedRandomSeed,
                        rhythmJudgeLevel: activeConfig.RhythmJudgeLevel,
                        twoHalves: layout.IsDouble,
                        releaseWindows: activeReleaseWindows,
                        playerName: config.PlayerName);
                }
                else
                {
                    replayRecorder?.Discard();
                }
            }
        }

        /// <summary>
        /// Draws the lanes as the player now wants them to look, for a paused play: how fast and which way the notes travel,
        /// the side of the scratch lane, the hit line, the gap between two halves and the visual offset. None of it is judged.
        /// The replay keeps the visual offset the play started with, and a watched replay is drawn with its own. The default
        /// scratch key depends on the side, so
        /// <paramref name="keysForSide"/> gives the lane keys again when the side changes.
        /// </summary>
        public void ShowWith(double scrollPixelsPerSecond, bool upscroll, ScratchSide scratchSide, double? receptorPosition,
            bool splitPlayfield, int visualOffsetMs, Func<VsrgKeybindMap> keysForSide)
        {
            if (activeConfig == null || keybindMap == null) return;
            playfield.ScrollPixelsPerSecond = scrollPixelsPerSecond;
            playfield.Upscroll = upscroll;
            playfield.ScratchSide = scratchSide;
            playfield.PlayerReceptorPosition = receptorPosition;
            playfield.SplitPlayfield = splitPlayfield;
            if (keybindMap.ScratchSide != scratchSide)
                keybindMap = keysForSide();
            if (activeReplayPlayer == null && !isAutoplay)
            {
                double rate = activeConfig.RatePermille / (double)InputTiming.RatePermilleScale;
                playfield.RenderOffsetMs = InputTiming.RenderOffset(sessionAudioOffsetMs, visualOffsetMs, rate);
            }
        }

        /// <summary>
        /// Updates the active live session's audio offset (global + local beatmap offset), updating judging ticks
        /// and playfield offsets immediately. No-op when watching a replay or running autoplay.
        /// </summary>
        public void UpdateSessionAudioOffset(int audioOffsetMs, int visualOffsetMs)
        {
            if (activeConfig == null || activeReplayPlayer != null || isAutoplay) return;
            int ratePermille = activeConfig.RatePermille;
            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            long pressOffsetTicks = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            sessionAudioOffsetMs = audioOffsetMs;
            activeConfig = activeConfig with { PressOffsetTicks = pressOffsetTicks };
            judgeSession?.SetPressOffsetTicks(pressOffsetTicks);
            playfield.JudgementOffsetMs = InputTiming.JudgementOffset(audioOffsetMs, rate);
            playfield.RenderOffsetMs = InputTiming.RenderOffset(audioOffsetMs, visualOffsetMs, rate);
        }

        public void HandleKeyDown(Key key, bool repeat, long rawChartTicks, double judgedTimeMs)
        {
            if (repeat || isAutoplay || IsWatchingReplay || isPaused || judgeSession == null || keybindMap == null)
                return;

            if (!keybindMap.TryResolveColumn(key, out byte column) || column >= heldKeysByColumn.Length)
                return;

            var held = heldKeysByColumn[column];
            if (!held.Add(key))
                return;

            // Dual-key alternating press (e.g., alternating scratch keys) cleanly re-triggers the lane
            // by releasing the previously held physical key's logical hold before asserting the new press.
            if (held.Count > 1 && activeOwnerKeyByColumn[column] != null)
                EmitColumnRelease(column, rawChartTicks);

            activeOwnerKeyByColumn[column] = key;
            EmitColumnPress(column, rawChartTicks);
        }

        public void HandleKeyUp(Key key, long rawChartTicks, double judgedTimeMs, double releaseTimeMs)
        {
            if (isAutoplay || IsWatchingReplay || judgeSession == null || keybindMap == null)
                return;

            // A key lets go of the lane it pressed, which may have another key by now (see ShowWith).
            int column = 0;
            while (column < heldKeysByColumn.Length && !heldKeysByColumn[column].Remove(key))
                column++;
            if (column == heldKeysByColumn.Length)
                return;

            if (activeOwnerKeyByColumn[column] == key)
            {
                activeOwnerKeyByColumn[column] = null;
                EmitColumnRelease((byte)column, rawChartTicks);
            }
        }

        /// <summary>Direct logical column press hook for programmatic drivers and tests.</summary>
        public void HandleColumnPress(byte column, long rawChartTicks)
        {
            if (isAutoplay || IsWatchingReplay || isPaused || judgeSession == null || activeConfig == null)
                return;
            if (column >= activeConfig.KeyCount)
                return;

            EmitColumnPress(column, rawChartTicks);
        }

        /// <summary>Direct logical column release hook for programmatic drivers and tests.</summary>
        public void HandleColumnRelease(byte column, long rawChartTicks)
        {
            if (isAutoplay || IsWatchingReplay || judgeSession == null || activeConfig == null)
                return;
            if (column >= activeConfig.KeyCount)
                return;

            EmitColumnRelease(column, rawChartTicks);
        }

        public void HandleText(char character, long rawChartTicks, double judgedTimeMs)
        {
            // VSRG mode does not consume text characters.
        }

        public void HandleReleaseAll(long rawChartTicks, double judgedTimeMs, double releaseTimeMs)
        {
            if (IsWatchingReplay || judgeSession == null)
                return;

            long judgedTicks = replayRecorder?.JudgedEventTicks(rawChartTicks) ?? rawChartTicks;
            for (int c = 0; c < heldKeysByColumn.Length; c++)
            {
                bool hadActiveOwner = activeOwnerKeyByColumn[c] != null;
                heldKeysByColumn[c].Clear();
                activeOwnerKeyByColumn[c] = null;
                if (hadActiveOwner)
                {
                    playfield.SetColumnPressed((byte)c, false);
                    judgeSession.Release((byte)c, judgedTicks);
                }
            }

            if (replayRecorder?.IsRecording == true)
                replayRecorder.RecordReleaseAll(rawChartTicks);

            // The player did not let these go, so no hold ends with a sound.
            noteSounds?.ForgetHolds();
            SyncNewEvents();
        }

        public void Update(double chartTimeMs, double elapsedFrameTimeMs)
        {
            playfield.CurrentTrackTime = chartTimeMs;
            if (isPaused || judgeSession == null)
                return;

            long rawTicks = InputTiming.MillisecondsToTicks(chartTimeMs);

            if (activeReplayPlayer != null)
            {
                activeReplayPlayer.AdvanceTo(
                    chartTimeMs,
                    OnReplayColumnEvent,
                    OnReplayPause,
                    OnReplayResume,
                    OnReplayAdvance);
            }
            else if (isAutoplay && autoplayEngine != null)
            {
                autoplayEngine.DrainDueActions(rawTicks, action =>
                {
                    playfield.SetColumnPressed(action.Column, action.IsPress);
                    if (action.IsPress)
                        judgeSession.Press(action.Column, action.ChartTicks);
                    else
                        judgeSession.Release(action.Column, action.ChartTicks);
                });
                judgeSession.AdvanceTo(rawTicks);
            }
            else
            {
                double behindMs = InputTiming.LateInputMs * activeConfig!.RatePermille / 1000.0;
                judgeSession.AdvanceTo(rawTicks - InputTiming.MillisecondsToTicks(behindMs));
                SettleHoldSounds(rawTicks);
            }

            SyncNewEvents();
            playfield.Update(chartTimeMs, elapsedFrameTimeMs);
        }

        public void Pause(long rawChartTicks, double judgedTimeMs, double wallClockMs)
        {
            if (isPaused) return;
            isPaused = true;
            pausedAtTicks = rawChartTicks;
            if (!IsWatchingReplay && judgeSession != null)
            {
                judgeSession.Pause(rawChartTicks);
                replayRecorder?.BeginPause(rawChartTicks, wallClockMs);
            }
        }

        public void Resume(double wallClockMs)
        {
            if (!isPaused) return;
            isPaused = false;
            if (!IsWatchingReplay && judgeSession != null)
            {
                // The clock stood still during the pause; the playfield's time may still be the infinite one a play starts with.
                judgeSession.Resume(pausedAtTicks);
                replayRecorder?.EndPause(wallClockMs);
            }
        }

        /// <summary>
        /// Judges the play up to <paramref name="chartTimeMs"/> and says whether no input from there on can change it
        /// (<see cref="IVsrgJudgeSession.EverythingJudged"/>).
        /// </summary>
        public bool EverythingJudgedBy(double chartTimeMs)
        {
            if (judgeSession == null) return false;
            long rawTicks = InputTiming.MillisecondsToTicks(chartTimeMs);
            judgeSession.AdvanceTo(rawTicks);
            return judgeSession.EverythingJudged(rawTicks);
        }

        public OrtrReplay? Finish(double chartTimeMs, double wallClockMs)
        {
            if (judgeSession == null)
            {
                replayRecorder?.Discard();
                return null;
            }

            if (activeReplayPlayer != null)
            {
                activeReplayPlayer.FlushRemaining(
                    OnReplayColumnEvent,
                    OnReplayPause,
                    OnReplayResume);
            }
            else if (isAutoplay && autoplayEngine != null)
            {
                long endTicks = InputTiming.MillisecondsToTicks(chartTimeMs);
                autoplayEngine.DrainDueActions(endTicks, action =>
                {
                    playfield.SetColumnPressed(action.Column, action.IsPress);
                    if (action.IsPress)
                        judgeSession.Press(action.Column, action.ChartTicks);
                    else
                        judgeSession.Release(action.Column, action.ChartTicks);
                });
            }

            lastSummary = judgeSession.Finish();
            SyncNewEvents();
            playfield.UpdateSummary(lastSummary);
            playfield.ClearPressedColumns();

            if (!IsWatchingReplay && !isAutoplay && replayRecorder?.IsVsrgRecording == true)
                return replayRecorder.Finish(lastSummary, wallClockMs);

            replayRecorder?.Discard();
            return null;
        }

        public void Draw(VeldridRenderer renderer, double chartTimeMs) =>
            playfield.Draw(renderer, chartTimeMs);

        public void Flush()
        {
            activeReplayPlayer = null;
            autoplayEngine = null;
            judgeSession = null;
            activeConfig = null;
            isPaused = false;
            isAutoplay = false;
            syncedEventCount = 0;
            lastKnownCombo = 0;
            comboBreakSound.Reset();
            lastSummary = null;
            playsNoteSounds = false;
            noteSounds = null;
            for (int c = 0; c < heldKeysByColumn.Length; c++)
            {
                heldKeysByColumn[c].Clear();
                activeOwnerKeyByColumn[c] = null;
            }
            playfield.Flush();
        }

        /// <summary>
        /// Builds a <see cref="PlayResult"/> populated directly from the authoritative <see cref="VsrgJudgeSummary"/>
        /// so the Results screen displays exact VSRG score, accuracy, combo, judgment counts, UR, and hit errors.
        /// </summary>
        public PlayResult BuildPlayResult(
            TextBuilt<string>? modsLabel,
            TextBuilt<string> playedText,
            bool hasReplay,
            TextBuilt<string>? judgeLabel,
            PlayResultR7View? alternateR7,
            bool isR7Selected,
            bool? canExport,
            bool canWatchReplay,
            string primaryActionLabel,
            string? replayPath,
            TextBuilt<string>? playerName,
            string? avatarPath,
            long avatarWriteTicks)
        {
            VsrgJudgeSummary summary = GetCurrentSummary() ?? new VsrgJudgeSummary(
                0, 10_000_000L, 100.0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.0, 0.0, Array.Empty<VsrgJudgeEvent>());

            double rate = activeConfig != null
                ? activeConfig.RatePermille / (double)InputTiming.RatePermilleScale
                : 1.0;
            if (rate <= 0.0 || !double.IsFinite(rate)) rate = 1.0;

            ulong rulesetId = activeRuleset?.RulesetId ?? OrtrReplay.RulesetVsrgContinuous;
            bool isRhythmJudge = rulesetId == OrtrReplay.RulesetRhythmJudgeLanes;
            var hitErrors = new List<double>(summary.Events.Count);
            for (int i = 0; i < summary.Events.Count; i++)
            {
                var ev = summary.Events[i];
                if (!ev.IsMineHit && !ev.IsRollEnd && ev.Judgement != HitResult.Miss && ev.Judgement != HitResult.None
                    && !(ev.IsRelease && isRhythmJudge))
                    hitErrors.Add(InputTiming.TicksToMilliseconds(ev.ErrorTicks) / rate);
            }

            double accuracy = summary.AccuracyE5 / 100_000.0;
            double windowBadMs = Math.Round(InputTiming.TicksToMilliseconds(activeWindows.Bad) / rate);
            double windowMarvelousMs = InputTiming.TicksToMilliseconds(activeWindows.Marvelous) / rate;
            double windowPerfectMs = InputTiming.TicksToMilliseconds(activeWindows.Perfect) / rate;
            double windowGreatMs = InputTiming.TicksToMilliseconds(activeWindows.Great) / rate;
            double windowGoodMs = InputTiming.TicksToMilliseconds(activeWindows.Good) / rate;
            string grade = isRhythmJudge
                ? RhythmJudgeRules.GradeOf(accuracy, (long)summary.Great + summary.Good + summary.Bad + summary.Miss + summary.MineHits)
                : PlayResult.GradeOf(accuracy, summary.Miss);

            return new PlayResult(
                grade,
                summary.Score,
                accuracy,
                summary.MaxCombo,
                summary.Marvelous,
                summary.Perfect,
                summary.Great,
                summary.Good,
                summary.Bad,
                summary.Miss,
                new TextBuilt<string>(() => RatingWords.Heading(official: false)),
                new TextBuilt<string>(() => RatingWords.Unrated()),
                hitErrors,
                windowBadMs,
                windowPerfectMs,
                windowGreatMs,
                modsLabel,
                playedText,
                HasReplay: hasReplay,
                JudgeLabelWords: judgeLabel,
                GoodWindowMs: windowGoodMs,
                AlternateR7: alternateR7,
                IsR7Selected: isR7Selected,
                CanExport: canExport,
                CanWatchReplay: canWatchReplay,
                PrimaryActionLabel: primaryActionLabel,
                ReplayPath: replayPath,
                StoredMeanErrorMs: summary.MeanErrorMs,
                StoredUnstableRate: summary.UnstableRate,
                PlayerNameWords: playerName,
                AvatarPath: avatarPath,
                AvatarWriteTicks: avatarWriteTicks,
                MarvelousWindowMs: windowMarvelousMs);
        }

        /// <summary>Converts <see cref="VsrgTransformOptions"/> into <see cref="VsrgModFlags"/>.</summary>
        public static VsrgModFlags ToModFlags(VsrgTransformOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            VsrgModFlags flags = VsrgModFlags.None;
            if (options.Mirror) flags |= VsrgModFlags.Mirror;
            if (options.Random) flags |= VsrgModFlags.Random;
            if (options.NoLongNotes) flags |= VsrgModFlags.NoLongNotes;
            if (options.NoMines) flags |= VsrgModFlags.NoMines;
            return flags;
        }

        /// <summary>Extracts deterministic VSRG chart-transform flags (including seeded Random) from a replay's stored mod list.</summary>
        public static VsrgModFlags ExtractVsrgModFlags(IReadOnlyList<string>? modIds) =>
            VsrgChartTransforms.TryParseFromMods(modIds, out var options)
                ? ToModFlags(options)
                : VsrgModFlags.None;

        private void EmitColumnPress(byte column, long rawChartTicks)
        {
            playfield.SetColumnPressed(column, true);
            long eventTicks = replayRecorder?.JudgedEventTicks(rawChartTicks) ?? rawChartTicks;
            VsrgPress press = judgeSession!.Press(column, eventTicks);
            // Started before anything else is done with the press, so that nothing adds to its delay.
            if (noteSounds != null && NoteSoundOutput is { } output)
                noteSounds.Press(column, press, eventTicks - activeConfig!.PressOffsetTicks, activeWindows.Miss, judgeSession, output);
            replayRecorder?.RecordColumnPress(column, rawChartTicks);
            SyncNewEvents();
        }

        private void EmitColumnRelease(byte column, long rawChartTicks)
        {
            playfield.SetColumnPressed(column, false);
            judgeSession!.Release(column, replayRecorder?.JudgedEventTicks(rawChartTicks) ?? rawChartTicks);
            SettleHoldSounds();
            replayRecorder?.RecordColumnRelease(column, rawChartTicks);
            SyncNewEvents();
        }

        // A release itself is silent; only the hold it completes can have an end to play.
        private void SettleHoldSounds(long clockTicks = long.MinValue)
        {
            if (noteSounds != null && NoteSoundOutput is { } output) noteSounds.SettleHolds(judgeSession!, output, clockTicks);
        }

        private void OnReplayColumnEvent(byte column, long rawChartTicks, bool isPress)
        {
            if (judgeSession == null) return;
            playfield.SetColumnPressed(column, isPress);
            if (isPress)
                judgeSession.Press(column, rawChartTicks);
            else
                judgeSession.Release(column, rawChartTicks);
        }

        private void OnReplayPause(long rawChartTicks) => judgeSession?.Pause(rawChartTicks);
        private void OnReplayResume(long rawChartTicks) => judgeSession?.Resume(rawChartTicks);
        private void OnReplayAdvance(long rawChartTicks) => judgeSession?.AdvanceTo(rawChartTicks);

        private void SyncNewEvents()
        {
            if (judgeSession == null) return;
            VsrgJudgeSummary summary = judgeSession.GetCurrentSummary();
            lastSummary = summary;
            playfield.UpdateSummary(summary);

            var events = summary.Events;
            int combo = lastKnownCombo;
            var notes = activeDifficulty?.Notes;
            for (int i = syncedEventCount; i < events.Count; i++)
            {
                VsrgJudgeEvent ev = events[i];
                double errorMs = InputTiming.TicksToMilliseconds(ev.ErrorTicks);
                double eventTimeMs = InputTiming.TicksToMilliseconds(ev.ChartTicks);
                HitResult result = ev.IsMineHit ? HitResult.Miss : ev.Judgement;
                if (result == HitResult.Miss) combo = 0;
                else if (result != HitResult.None) combo++;
                bool brokeCombo = comboBreakSound.Judged(result, combo);

                if (ev.IsMineHit)
                {
                    if (brokeCombo)
                        audioManager.PlaySample("combobreak");
                }
                else if (ev.Judgement != HitResult.Miss && ev.Judgement != HitResult.None)
                {
                    // The end of a roll is no hit of the player's.
                    if (!playsNoteSounds && !ev.IsRollEnd) audioManager.PlaySample("hitsound");
                }
                else if (brokeCombo)
                {
                    audioManager.PlaySample("combobreak");
                }

                playfield.NotifyJudgment(in ev, eventTimeMs);

                if (!ev.IsMineHit && ev.Judgement != HitResult.None)
                {
                    HitNote? note = notes != null && (uint)ev.NoteIndex < (uint)notes.Count ? notes[ev.NoteIndex] : null;
                    scoreProcessor.ApplyJudgment(
                        ev.Judgement,
                        errorMs,
                        eventTimeMs,
                        $"C{ev.Column}",
                        note,
                        ev.ErrorTicks,
                        // Rhythm Judge releases have windows of their own, so they stay off the timing bar, and so does the
                        // end of a roll, which nothing timed.
                        isRelease: ev.IsRollEnd || (ev.IsRelease && activeRuleset?.RulesetId == OrtrReplay.RulesetRhythmJudgeLanes),
                        mode: GameMode.Vsrg);
                }
            }

            // A hold let go early ends the combo without an event of its own. It sounds like a miss, as in RhythmTyper.
            if (summary.Combo < combo && comboBreakSound.Judged(HitResult.Miss, summary.Combo))
                audioManager.PlaySample("combobreak");

            syncedEventCount = events.Count;
            lastKnownCombo = summary.Combo;
        }
    }
}
