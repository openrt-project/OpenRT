using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// Common playfield rendering and update surface shared by gameplay modes (Typing and VSRG).
    /// </summary>
    public interface IPlayfield
    {
        /// <summary>Loads <paramref name="difficulty"/> and prepares per-chart playfield state.</summary>
        void LoadDifficulty(BeatmapDifficulty difficulty);

        /// <summary>Advances animations and time-dependent state to <paramref name="chartTimeMs"/>.</summary>
        void Update(double chartTimeMs);

        /// <summary>Recomputes playfield geometry for the active viewport size in pixels.</summary>
        void UpdateLayout(int viewportWidth, int viewportHeight);

        /// <summary>Draws the playfield at <paramref name="chartTimeMs"/> via <paramref name="renderer"/>.</summary>
        void Draw(VeldridRenderer renderer, double chartTimeMs);
    }

    /// <summary>
    /// Immutable session startup parameters passed to <see cref="IGameMode.BeginSession"/>.
    /// </summary>
    public sealed record GameModeSessionConfig
    {
        public BeatmapSet? Set { get; init; }
        public required BeatmapDifficulty Difficulty { get; init; }

        /// <summary>
        /// The keymode a lane play is played in, one with as many lanes as the chart; null for the chart's own layout. A
        /// watched replay is shown in the keymode it stores.
        /// </summary>
        public KeymodeKey? Keymode { get; init; }
        public double PlaybackRate { get; init; } = 1.0;
        public int AudioOffsetMs { get; init; }
        public int VisualOffsetMs { get; init; }
        public int ReleaseOffsetMs { get; init; }
        public bool IsAutoplay { get; init; }
        public bool OfficialMode { get; init; }
        public bool OfficialSpeedScalesOd { get; init; } = true;
        public int JudgeLevel { get; init; } = JudgeLevels.Standard;
        /// <summary>The Rhythm Judge level of a play under a Rhythm Judge ruleset.</summary>
        public int RhythmJudgeLevel { get; init; } = RhythmJudgeRules.DefaultLevel;
        /// <summary>The rules of a typing play: <see cref="OrtrReplay.RulesetRhythmJudgeTyping"/> judges it by <see cref="RhythmJudgeLevel"/>.</summary>
        public ulong TypingRulesetId { get; init; } = OrtrReplay.RulesetOpenRt;
        public double? OdOverride { get; init; }
        public double WindowScale { get; init; } = 1.0;
        public IReadOnlyList<string>? ActiveModIds { get; init; }
        public VsrgModFlags VsrgModFlags { get; init; }
        public int RandomSeed { get; init; }
        public bool ShuffleScratch { get; init; }
        public ulong VsrgRulesetId { get; init; } = OrtrReplay.RulesetVsrgContinuous;
        public double VsrgScrollPixelsPerSecond { get; init; } = 900.0;
        public bool VsrgUpscroll { get; init; }
        public ScratchSide VsrgScratchSide { get; init; } = ScratchSide.Left;
        /// <summary>The player's own hit line position, or null for the lane skin's.</summary>
        public double? VsrgReceptorPosition { get; init; }
        /// <summary>Whether a lane chart made for two halves is drawn with a gap between them.</summary>
        public bool VsrgSplitPlayfield { get; init; } = true;
        public VsrgKeybindMap? KeybindMap { get; init; }
        public ReplayPlayer? ReplayPlayer { get; init; }
        public ReplayRecorder? ReplayRecorder { get; init; }
        public bool RecordReplay { get; init; }
        public string? ProfileId { get; init; }
        public string? PlayerName { get; init; }
        public bool StoryboardVisualsEnabled { get; init; } = true;
        public DateTimeOffset? PlayedAtUtc { get; init; }
    }

    /// <summary>
    /// Mode-specific gameplay coordinator owning playfield, judging, autoplay, input routing, and replay recording/playback.
    /// </summary>
    public interface IGameMode
    {
        /// <summary>The gameplay mode implemented by this coordinator.</summary>
        GameMode Mode { get; }

        /// <summary>The playfield rendered and laid out for this mode.</summary>
        IPlayfield Playfield { get; }

        /// <summary>Whether autoplay currently drives inputs for this session.</summary>
        bool IsAutoplay { get; }

        /// <summary>Whether a recorded replay currently drives this session.</summary>
        bool IsWatchingReplay { get; }

        /// <summary>Starts or restarts a gameplay session with <paramref name="config"/>.</summary>
        void BeginSession(GameModeSessionConfig config);

        /// <summary>Routes a key press event during active gameplay.</summary>
        void HandleKeyDown(Key key, bool repeat, long rawChartTicks, double judgedTimeMs);

        /// <summary>Routes a key release event during active gameplay.</summary>
        void HandleKeyUp(Key key, long rawChartTicks, double judgedTimeMs, double releaseTimeMs);

        /// <summary>Routes a typed Unicode character during active gameplay.</summary>
        void HandleText(char character, long rawChartTicks, double judgedTimeMs);

        /// <summary>Releases all currently held keys (for focus loss or abrupt exit).</summary>
        void HandleReleaseAll(long rawChartTicks, double judgedTimeMs, double releaseTimeMs);

        /// <summary>Advances gameplay state for one update step.</summary>
        void Update(double chartTimeMs, double elapsedFrameTimeMs);

        /// <summary>Pauses gameplay and active holds at <paramref name="rawChartTicks"/>.</summary>
        void Pause(long rawChartTicks, double judgedTimeMs, double wallClockMs);

        /// <summary>Resumes gameplay after a pause.</summary>
        void Resume(double wallClockMs);

        /// <summary>
        /// Completes the active session, draining remaining replay/note state and returning the finalized
        /// <see cref="OrtrReplay"/> when recording was active.
        /// </summary>
        OrtrReplay? Finish(double chartTimeMs, double wallClockMs);

        /// <summary>Draws the mode's playfield at <paramref name="chartTimeMs"/>.</summary>
        void Draw(VeldridRenderer renderer, double chartTimeMs);

        /// <summary>Clears transient play state when leaving gameplay without finishing.</summary>
        void Flush();
    }
}
