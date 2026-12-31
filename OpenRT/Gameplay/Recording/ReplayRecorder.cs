using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Recording
{
    /// <summary>
    /// Captures one non-autoplay play session's raw chart-clock key events, typing inputs, pauses, and
    /// header metadata on the update thread, producing a canonical <see cref="OrtrReplay"/> on finish.
    /// </summary>
    public sealed class ReplayRecorder
    {
        /// <summary>Prefix used in <see cref="OrtrReplay.Mods"/> to carry the active OD override value.</summary>
        public const string OdOverrideModPrefix = OdOverrideMod.Id + "=";

        private const string AutoplayModId = "autoplay";

        private readonly bool[] keyDown = new bool[FormatKeys.KeyCount];
        private readonly List<OrtrEvent> events = new();
        private readonly List<OrtrTypingInput> typing = new();
        private readonly List<OrtrPause> pauses = new();

        private bool isRecording;
        private ulong activeRuleset = OrtrReplay.RulesetOpenRt;
        private string activeRulesVersion = OrtrPackage.SupportedOpenRtRulesVersion;
        private int? activeKeyCount;
        private ulong? activeScratchMask;
        private int? activeHalves;
        private OrtrLaneLayout? activeMapLayout;
        private byte[]? chartHashBytes;
        private string? activeChartHash;
        private long firstTicks;
        private string? sourceFileSha256;
        private string? readingVersion;
        private string? sourceChart;
        private string? bmsMd5;
        private string? mapId;
        private string? chartId;
        private string? chartName;
        private string? profileId;
        private string? recordedPlayerName;
        private string? lastFinishedPlayerName;
        private ulong playedAtUnixSeconds;
        private string gameVersion = GameVersion.Current;
        private List<string> mods = new();
        private ulong ratePermille = InputTiming.RatePermilleScale;
        private long audioOffsetMs;
        private long visualOffsetMs;
        private long releaseOffsetMs;
        private long[]? windowsTicks;
        private long[]? releaseWindowsTicks;
        private int? activeRhythmJudgeLevel;
        private bool? storyboardVisuals;

        private bool hasLastEventTicks;
        private long lastEventTicks;
        private bool hasLastTypingTicks;
        private long lastTypingTicks;
        private bool hasLastPauseTicks;
        private long lastPauseTicks;

        private bool pauseActive;
        private long pauseStartTicks;
        private double pauseStartWallMs;
        private int pauseStartEventIndex;

        /// <summary>Whether a non-autoplay recording session is currently active.</summary>
        public bool IsRecording => isRecording;

        /// <summary>Whether the active recording session targets a VSRG ruleset (2, 3 or 5).</summary>
        public bool IsVsrgRecording =>
            isRecording && activeRuleset is OrtrReplay.RulesetVsrgContinuous or OrtrReplay.RulesetVsrgTimedOd or OrtrReplay.RulesetRhythmJudgeLanes;

        /// <summary>Active ruleset identifier of the current recording session.</summary>
        public ulong ActiveRuleset => activeRuleset;

        /// <summary>
        /// Takes a key input the live play is about to judge and returns the chart tick to judge it at: the one the replay
        /// stores it at, so that the saved file judges every input as the play did. A stored time never goes back before the
        /// last pause or before an input already taken, whether that one is stored or not, so an input that arrives stamped
        /// earlier is moved up. Without a recording it returns <paramref name="rawChartTicks"/>.
        /// </summary>
        public long JudgedEventTicks(long rawChartTicks) => isRecording ? ClampMonotonicEventTicks(rawChartTicks) : rawChartTicks;

        /// <summary><see cref="JudgedEventTicks"/> for a typed character, a Backspace or a free typing toggle.</summary>
        public long JudgedTypingTicks(long rawChartTicks) => isRecording ? ClampMonotonicTypingTicks(rawChartTicks) : rawChartTicks;

        /// <summary>Whether the active recording session is currently inside an open pause.</summary>
        public bool IsPaused => isRecording && pauseActive;

        /// <summary>64-character lowercase hex chart hash of the active session, or <c>null</c> when idle.</summary>
        public string? ActiveChartHash => isRecording ? activeChartHash : null;

        /// <summary>
        /// Normalized player display name active for the current recording session (never written into <c>.ortr</c> CBOR),
        /// or <c>null</c> when idle or blank.
        /// </summary>
        public string? ActivePlayerName => isRecording ? recordedPlayerName : null;

        /// <summary>
        /// Normalized player display name captured when the most recent recording finished, or <c>null</c> after
        /// <see cref="Discard"/> or when blank.
        /// </summary>
        public string? LastFinishedPlayerName => lastFinishedPlayerName;

        /// <summary>Number of recorded key press/release events in the active session.</summary>
        public int EventCount => events.Count;

        /// <summary>Audio offset in milliseconds currently stored for the active recording session.</summary>
        public long AudioOffsetMs => audioOffsetMs;

        /// <summary>Updates the recorded audio offset (global + local beatmap offset) on an active recording session.</summary>
        public void UpdateAudioOffset(int newAudioOffsetMs)
        {
            if (!isRecording) return;
            ValidateOffsetProducts((int)ratePermille, newAudioOffsetMs, (int)visualOffsetMs, (int)releaseOffsetMs);
            audioOffsetMs = newAudioOffsetMs;
        }

        /// <summary>Number of recorded typing inputs in the active session.</summary>
        public int TypingCount => typing.Count;

        /// <summary>Number of completed pauses in the active session.</summary>
        public int PauseCount => pauses.Count;

        /// <summary>Formats an active OD override as an <c>.ortr</c> mod tag (e.g. <c>"od-override=8.5"</c>).</summary>
        public static string FormatOdOverrideMod(double od) =>
            OdOverrideModPrefix + OdOverrideMod.Format(OdOverrideMod.Normalize(od));

        /// <summary>Parses an <c>"od-override=&lt;value&gt;"</c> tag from <see cref="OrtrReplay.Mods"/>.</summary>
        public static bool TryParseOdOverrideMod(string? modId, out double od)
        {
            od = 0.0;
            if (string.IsNullOrEmpty(modId) || !modId.StartsWith(OdOverrideModPrefix, StringComparison.Ordinal))
                return false;

            string raw = modId[OdOverrideModPrefix.Length..];
            if (raw.Length == 0 || char.IsWhiteSpace(raw[0]) || char.IsWhiteSpace(raw[^1]))
                return false;

            if (!double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double parsed)
                || !double.IsFinite(parsed)
                || parsed < OdOverrideMod.Min
                || parsed > OdOverrideMod.Max)
            {
                return false;
            }

            od = OdOverrideMod.Normalize(parsed);
            return true;
        }

        /// <summary>Extracts the normalized OD override value from a replay's mod list, or <c>null</c> when absent.</summary>
        public static double? ExtractOdOverride(IEnumerable<string>? modIds)
        {
            if (modIds is null) return null;
            foreach (string modId in modIds)
            {
                if (TryParseOdOverrideMod(modId, out double od))
                    return od;
            }
            return null;
        }

        /// <summary>
        /// Begins a new recording session of a typing play of <paramref name="diff"/>. Discards any prior session first.
        /// Returns <c>false</c> without starting when autoplay is active or <see cref="NotesIdentity.Resolve"/>
        /// cannot derive a valid chart identity. With <paramref name="rhythmJudgeLevel"/> the play is recorded as Rhythm Judge
        /// (<see cref="OrtrReplay.RulesetRhythmJudgeTyping"/>): <paramref name="windows"/> are then that level's press windows,
        /// and the replay stores the level with its release windows.
        /// </summary>
        public bool Start(
            BeatmapSet? set,
            BeatmapDifficulty diff,
            TickJudgeWindows windows,
            double playbackRate,
            int audioOffsetMs,
            int visualOffsetMs,
            int releaseOffsetMs,
            IEnumerable<string>? activeModIds = null,
            double? odOverride = null,
            string? profileId = null,
            bool storyboardVisualsEnabled = true,
            bool isAutoplay = false,
            DateTimeOffset? playedAtUtc = null,
            string? gameVersion = null,
            int? rhythmJudgeLevel = null,
            TickJudgeWindows? releaseWindows = null,
            string? playerName = null)
        {
            ArgumentNullException.ThrowIfNull(diff);
            Discard();

            if (isAutoplay || !TryBuildModList(activeModIds, odOverride, out var resolvedMods))
                return false;

            windows.Validate();
            if (windows.Miss > OrtrPackage.MaxTimeMagnitudeTicks)
                throw new ArgumentOutOfRangeException(nameof(windows), windows.Miss,
                    $"ERR_REPLAY_RECORDER_WINDOWS_OUT_OF_RANGE: hit window {windows.Miss} exceeds max tick range.");

            int permille = InputTiming.RateToPermille(playbackRate);
            ValidateOffsetProducts(permille, audioOffsetMs, visualOffsetMs, releaseOffsetMs);

            TickJudgeWindows resolvedRelease;
            if (rhythmJudgeLevel is int level)
            {
                resolvedRelease = RhythmJudgeRules.ReleaseWindows(level, permille);
            }
            else
            {
                resolvedRelease = releaseWindows ?? (OfficialRtRules.IsOfficialRtWindows(windows)
                    ? OfficialRtRules.ScaleReleaseWindows(windows)
                    : windows);
                resolvedRelease.Validate();
                if (resolvedRelease.Miss > OrtrPackage.MaxTimeMagnitudeTicks)
                    throw new ArgumentOutOfRangeException(nameof(releaseWindows), resolvedRelease.Miss,
                        $"ERR_REPLAY_RECORDER_WINDOWS_OUT_OF_RANGE: release window {resolvedRelease.Miss} exceeds max tick range.");
            }

            string? hashHex = NotesIdentity.Resolve(diff);
            if (hashHex is null)
                return false;

            BeatmapSet? effectiveSet = set ?? diff.ParentSet;
            chartHashBytes = Convert.FromHexString(hashHex);
            activeChartHash = hashHex;
            firstTicks = diff.FirstTicks;
            sourceFileSha256 = NotesIdentity.IsValidHex(diff.SourceFileSha256) ? diff.SourceFileSha256 : null;
            readingVersion = NullIfEmpty(diff.ReadingVersion);
            sourceChart = NullIfEmpty(diff.SourceChart);
            bmsMd5 = ChartReading.IsValidMd5Hex(diff.BmsMd5) ? diff.BmsMd5 : null;
            mapId = NullIfEmpty(effectiveSet?.Meta.MapsetId);
            chartId = NullIfEmpty(diff.DiffId);
            chartName = NullIfEmpty(diff.Name);
            this.profileId = NormalizeProfileIdOrNull(profileId);
            recordedPlayerName = NormalizePlayerOrNull(playerName);
            long unixSeconds = (playedAtUtc ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
            playedAtUnixSeconds = unixSeconds > 0 ? (ulong)unixSeconds : 0UL;
            this.gameVersion = string.IsNullOrWhiteSpace(gameVersion) ? GameVersion.Current : gameVersion;
            mods = resolvedMods;
            ratePermille = (ulong)permille;
            this.audioOffsetMs = audioOffsetMs;
            this.visualOffsetMs = visualOffsetMs;
            this.releaseOffsetMs = releaseOffsetMs;
            windowsTicks = new[] { windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, windows.Miss };
            releaseWindowsTicks = new[] { resolvedRelease.Marvelous, resolvedRelease.Perfect, resolvedRelease.Great, resolvedRelease.Good, resolvedRelease.Bad, resolvedRelease.Miss };
            storyboardVisuals = effectiveSet?.HasStoryboard == true ? storyboardVisualsEnabled : null;
            activeRuleset = OrtrReplay.RulesetOpenRt;
            activeRulesVersion = OrtrPackage.SupportedOpenRtRulesVersion;
            if (rhythmJudgeLevel is int rjLevel)
            {
                activeRhythmJudgeLevel = rjLevel;
                activeRuleset = OrtrReplay.RulesetRhythmJudgeTyping;
                activeRulesVersion = OrtrPackage.RhythmJudgeTypingRulesVersion;
            }
            activeKeyCount = null;
            activeScratchMask = null;
            activeHalves = null;
            activeMapLayout = null;
            isRecording = true;
            return true;
        }

        /// <summary>
        /// Begins a new VSRG recording session for <paramref name="diff"/> under <paramref name="ruleset"/>
        /// (<see cref="OrtrReplay.RulesetVsrgContinuous"/>, <see cref="OrtrReplay.RulesetVsrgTimedOd"/> or
        /// <see cref="OrtrReplay.RulesetRhythmJudgeLanes"/>). Discards any prior session first.
        /// Returns <c>false</c> without starting when autoplay is active or chart identity cannot be resolved.
        /// Under <see cref="OrtrReplay.RulesetRhythmJudgeLanes"/> <paramref name="rhythmJudgeLevel"/> is required, and the replay
        /// stores it with the release windows of that level; other rulesets ignore it.
        /// </summary>
        public bool Start(
            BeatmapSet? set,
            BeatmapDifficulty diff,
            ulong ruleset,
            int keyCount,
            ulong scratchMask,
            TickJudgeWindows windows,
            double playbackRate,
            int audioOffsetMs,
            int visualOffsetMs,
            int releaseOffsetMs,
            IEnumerable<string>? activeModIds = null,
            double? odOverride = null,
            string? profileId = null,
            bool storyboardVisualsEnabled = true,
            bool isAutoplay = false,
            DateTimeOffset? playedAtUtc = null,
            string? gameVersion = null,
            int? randomSeed = null,
            int? rhythmJudgeLevel = null,
            bool twoHalves = false,
            TickJudgeWindows? releaseWindows = null,
            string? playerName = null)
        {
            ArgumentNullException.ThrowIfNull(diff);
            Discard();

            if (!VsrgRulesetRegistry.TryGet(ruleset, out var vsrgRuleset))
                throw new ArgumentOutOfRangeException(nameof(ruleset), ruleset,
                    $"ERR_REPLAY_RECORDER_RULESET_UNSUPPORTED: VSRG ruleset {ruleset} is not supported.");

            if (!FormatKeys.IsValidVsrgKeyCount(keyCount))
                throw new ArgumentOutOfRangeException(nameof(keyCount), keyCount,
                    $"ERR_REPLAY_RECORDER_INVALID_KEYCOUNT: keyCount must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}, got {keyCount}.");

            ulong validMask = (1UL << keyCount) - 1UL;
            if ((scratchMask & ~validMask) != 0UL)
                throw new ArgumentOutOfRangeException(nameof(scratchMask), scratchMask,
                    $"ERR_REPLAY_RECORDER_INVALID_SCRATCH_MASK: scratchMask 0x{scratchMask:X} has bits outside 0..{keyCount - 1}.");

            if (isAutoplay || !TryBuildModList(activeModIds, odOverride, out var resolvedMods, randomSeed))
                return false;

            windows.Validate();
            if (windows.Miss > OrtrPackage.MaxTimeMagnitudeTicks)
                throw new ArgumentOutOfRangeException(nameof(windows), windows.Miss,
                    $"ERR_REPLAY_RECORDER_WINDOWS_OUT_OF_RANGE: hit window {windows.Miss} exceeds max tick range.");

            int permille = InputTiming.RateToPermille(playbackRate);
            ValidateOffsetProducts(permille, audioOffsetMs, visualOffsetMs, releaseOffsetMs);

            TickJudgeWindows resolvedRelease;
            if (vsrgRuleset.RulesetId == OrtrReplay.RulesetRhythmJudgeLanes)
            {
                if (rhythmJudgeLevel is not int level)
                    throw new ArgumentNullException(nameof(rhythmJudgeLevel),
                        "ERR_REPLAY_RECORDER_RHYTHM_JUDGE_LEVEL_MISSING: a Rhythm Judge replay needs its level.");
                resolvedRelease = RhythmJudgeRules.ReleaseWindows(level, permille);
            }
            else if (releaseWindows is TickJudgeWindows explicitRelease)
            {
                explicitRelease.Validate();
                if (explicitRelease.Miss > OrtrPackage.MaxTimeMagnitudeTicks)
                    throw new ArgumentOutOfRangeException(nameof(releaseWindows), explicitRelease.Miss,
                        $"ERR_REPLAY_RECORDER_WINDOWS_OUT_OF_RANGE: release window {explicitRelease.Miss} exceeds max tick range.");
                resolvedRelease = explicitRelease;
            }
            else if (vsrgRuleset.RulesetId == OrtrReplay.RulesetVsrgTimedOd)
            {
                resolvedRelease = VsrgTimedOdRuleset.ComputeReleaseWindows(
                    new VsrgJudgeConfig(keyCount, scratchMask, permille, odOverride ?? diff.OverallDifficulty, JudgeLevels.Standard, 1.0));
            }
            else
            {
                resolvedRelease = windows;
            }

            string? hashHex = NotesIdentity.Resolve(diff);
            if (hashHex is null)
                return false;

            BeatmapSet? effectiveSet = set ?? diff.ParentSet;
            chartHashBytes = Convert.FromHexString(hashHex);
            activeChartHash = hashHex;
            firstTicks = diff.FirstTicks;
            sourceFileSha256 = NotesIdentity.IsValidHex(diff.SourceFileSha256) ? diff.SourceFileSha256 : null;
            readingVersion = NullIfEmpty(diff.ReadingVersion);
            sourceChart = NullIfEmpty(diff.SourceChart);
            bmsMd5 = ChartReading.IsValidMd5Hex(diff.BmsMd5) ? diff.BmsMd5 : null;
            mapId = NullIfEmpty(effectiveSet?.Meta.MapsetId);
            chartId = NullIfEmpty(diff.DiffId);
            chartName = NullIfEmpty(diff.Name);
            this.profileId = NormalizeProfileIdOrNull(profileId);
            recordedPlayerName = NormalizePlayerOrNull(playerName);
            long unixSeconds = (playedAtUtc ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
            playedAtUnixSeconds = unixSeconds > 0 ? (ulong)unixSeconds : 0UL;
            this.gameVersion = string.IsNullOrWhiteSpace(gameVersion) ? GameVersion.Current : gameVersion;
            mods = resolvedMods;
            ratePermille = (ulong)permille;
            this.audioOffsetMs = audioOffsetMs;
            this.visualOffsetMs = visualOffsetMs;
            this.releaseOffsetMs = releaseOffsetMs;
            windowsTicks = new[] { windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, windows.Miss };
            releaseWindowsTicks = new[] { resolvedRelease.Marvelous, resolvedRelease.Perfect, resolvedRelease.Great, resolvedRelease.Good, resolvedRelease.Bad, resolvedRelease.Miss };
            if (vsrgRuleset.RulesetId == OrtrReplay.RulesetRhythmJudgeLanes)
                activeRhythmJudgeLevel = rhythmJudgeLevel;
            storyboardVisuals = effectiveSet?.HasStoryboard == true ? storyboardVisualsEnabled : null;
            activeRuleset = vsrgRuleset.RulesetId;
            activeRulesVersion = vsrgRuleset.RulesVersion;
            activeKeyCount = keyCount;
            activeScratchMask = scratchMask != 0UL ? scratchMask : null;
            activeHalves = new KeymodeKey(GameMode.Vsrg, keyCount, scratchMask, twoHalves).IsDouble ? 2 : null;
            if (diff.Mode == GameMode.Vsrg && FormatKeys.IsValidVsrgKeyCount(diff.KeyCount))
            {
                ulong mapScratch = diff.ScratchMask & ((1UL << diff.KeyCount) - 1UL);
                bool mapTwoHalves = diff.TwoHalves && KeymodeKey.Double(diff.KeyCount, mapScratch).IsDouble;
                activeMapLayout = new OrtrLaneLayout(diff.KeyCount, mapScratch, mapTwoHalves);
            }
            else
            {
                activeMapLayout = null;
            }
            isRecording = true;
            return true;
        }

        /// <summary>Records a VSRG lane press (<c>0..keyCount-1</c>) in raw chart-clock ticks, ignoring repeats and out-of-range lanes.</summary>
        public void RecordColumnPress(byte column, long rawChartTicks)
        {
            if (!IsVsrgRecording || activeKeyCount is not int kc || column >= kc)
                return;
            if (keyDown[column] || events.Count >= OrtrPackage.MaxEvents)
                return;

            keyDown[column] = true;
            long ticks = ClampMonotonicEventTicks(rawChartTicks);
            events.Add(new OrtrEvent(ticks, column, OrtrEventKind.Press));
        }

        /// <summary>Records a VSRG lane release (<c>0..keyCount-1</c>) in raw chart-clock ticks, ignoring stray releases and out-of-range lanes.</summary>
        public void RecordColumnRelease(byte column, long rawChartTicks)
        {
            if (!IsVsrgRecording || activeKeyCount is not int kc || column >= kc)
                return;
            if (!keyDown[column] || events.Count >= OrtrPackage.MaxEvents)
                return;

            keyDown[column] = false;
            long ticks = ClampMonotonicEventTicks(rawChartTicks);
            events.Add(new OrtrEvent(ticks, column, OrtrEventKind.Release));
        }

        /// <summary>Records a key press in raw chart-clock ticks before offset subtraction, ignoring repeats and off-layout keys.</summary>
        public void RecordKeyDown(string keyName, long rawChartTicks)
        {
            if (!isRecording || !FormatKeys.TryFromPlayfield(keyName, out byte keyNum))
                return;
            if (keyDown[keyNum] || events.Count >= OrtrPackage.MaxEvents)
                return;

            keyDown[keyNum] = true;
            long ticks = ClampMonotonicEventTicks(rawChartTicks);
            events.Add(new OrtrEvent(ticks, keyNum, OrtrEventKind.Press));
        }

        /// <summary>Records a key release in raw chart-clock ticks before offset subtraction, ignoring stray releases and off-layout keys.</summary>
        public void RecordKeyUp(string keyName, long rawChartTicks)
        {
            if (!isRecording || !FormatKeys.TryFromPlayfield(keyName, out byte keyNum))
                return;
            if (!keyDown[keyNum] || events.Count >= OrtrPackage.MaxEvents)
                return;

            keyDown[keyNum] = false;
            long ticks = ClampMonotonicEventTicks(rawChartTicks);
            events.Add(new OrtrEvent(ticks, keyNum, OrtrEventKind.Release));
        }

        /// <summary>Records releases for all currently held keys or VSRG columns in ascending index order.</summary>
        public void RecordReleaseAll(long rawChartTicks)
        {
            if (!isRecording)
                return;

            int keyLimit = IsVsrgRecording && activeKeyCount is int kc ? kc : FormatKeys.KeyCount;
            long? clampedTicks = null;
            for (byte keyNum = 0; keyNum < keyLimit; keyNum++)
            {
                if (!keyDown[keyNum])
                    continue;
                if (events.Count >= OrtrPackage.MaxEvents)
                    break;

                keyDown[keyNum] = false;
                clampedTicks ??= ClampMonotonicEventTicks(rawChartTicks);
                events.Add(new OrtrEvent(clampedTicks.Value, keyNum, OrtrEventKind.Release));
            }
        }

        /// <summary>
        /// Records a typed Unicode character in raw chart-clock ticks; lone UTF-16 surrogates are ignored. What is typed in the
        /// free typing box is recorded too, on purpose: a replay shows the box to whoever watches.
        /// </summary>
        public void RecordTypingChar(long rawChartTicks, char ch)
        {
            if (!isRecording || char.IsSurrogate(ch) || typing.Count >= OrtrPackage.MaxTypingInputs)
                return;

            long ticks = ClampMonotonicTypingTicks(rawChartTicks);
            typing.Add(new OrtrTypingInput(ticks, OrtrTypingKind.Char, ch));
        }

        /// <summary>Records a typing Backspace/Delete input in raw chart-clock ticks.</summary>
        public void RecordTypingBackspace(long rawChartTicks)
        {
            if (!isRecording || typing.Count >= OrtrPackage.MaxTypingInputs)
                return;

            long ticks = ClampMonotonicTypingTicks(rawChartTicks);
            typing.Add(new OrtrTypingInput(ticks, OrtrTypingKind.Backspace, 0));
        }

        /// <summary>Records a successful free-typing toggle in raw chart-clock ticks.</summary>
        public void RecordFreeTypingToggle(long rawChartTicks)
        {
            if (!isRecording || typing.Count >= OrtrPackage.MaxTypingInputs)
                return;

            long ticks = ClampMonotonicTypingTicks(rawChartTicks);
            typing.Add(new OrtrTypingInput(ticks, OrtrTypingKind.FreeToggle, 0));
        }

        /// <summary>Opens a pause slice starting at the current event count; nested calls while paused are ignored.</summary>
        public void BeginPause(long rawChartTicks, double wallClockMs)
        {
            if (!isRecording || pauseActive)
                return;

            long ticks = ClampTickRange(rawChartTicks);
            if (hasLastPauseTicks && ticks < lastPauseTicks)
                ticks = lastPauseTicks;

            pauseStartTicks = ticks;
            pauseStartWallMs = wallClockMs;
            pauseStartEventIndex = events.Count;
            pauseActive = true;
        }

        /// <summary>Closes the active pause slice and records its wall-clock duration and event index range.</summary>
        public void EndPause(double wallClockMs)
        {
            if (!isRecording || !pauseActive)
                return;

            double deltaMs = wallClockMs - pauseStartWallMs;
            ulong durationMs;
            if (!double.IsFinite(deltaMs) || deltaMs <= 0.0)
                durationMs = 0UL;
            else if (deltaMs >= (double)ulong.MaxValue)
                durationMs = ulong.MaxValue;
            else
                durationMs = (ulong)Math.Round(deltaMs, MidpointRounding.AwayFromZero);

            if (pauses.Count < OrtrPackage.MaxPauses)
                pauses.Add(new OrtrPause(pauseStartTicks, durationMs, pauseStartEventIndex, events.Count));

            lastPauseTicks = pauseStartTicks;
            hasLastPauseTicks = true;
            pauseActive = false;
        }

        /// <summary>Ends and clears the active recording session; nothing of it is kept.</summary>
        public void Discard()
        {
            isRecording = false;
            activeRuleset = OrtrReplay.RulesetOpenRt;
            activeRulesVersion = OrtrPackage.SupportedOpenRtRulesVersion;
            activeKeyCount = null;
            activeScratchMask = null;
            activeHalves = null;
            activeMapLayout = null;
            Array.Clear(keyDown);
            events.Clear();
            typing.Clear();
            pauses.Clear();

            chartHashBytes = null;
            activeChartHash = null;
            firstTicks = 0;
            sourceFileSha256 = null;
            readingVersion = null;
            sourceChart = null;
            bmsMd5 = null;
            mapId = null;
            chartId = null;
            chartName = null;
            profileId = null;
            recordedPlayerName = null;
            lastFinishedPlayerName = null;
            playedAtUnixSeconds = 0;
            gameVersion = GameVersion.Current;
            mods = new List<string>();
            ratePermille = InputTiming.RatePermilleScale;
            audioOffsetMs = 0;
            visualOffsetMs = 0;
            releaseOffsetMs = 0;
            windowsTicks = null;
            releaseWindowsTicks = null;
            activeRhythmJudgeLevel = null;
            storyboardVisuals = null;

            hasLastEventTicks = false;
            lastEventTicks = 0;
            hasLastTypingTicks = false;
            lastTypingTicks = 0;
            hasLastPauseTicks = false;
            lastPauseTicks = 0;

            pauseActive = false;
            pauseStartTicks = 0;
            pauseStartWallMs = 0.0;
            pauseStartEventIndex = 0;
        }

        /// <summary>
        /// Completes the active recording session with summary results from <paramref name="score"/>, closes any
        /// still-open pause slice, clears the recorder, and returns the immutable <see cref="OrtrReplay"/> snapshot.
        /// Returns <c>null</c> when no session is active.
        /// </summary>
        public OrtrReplay? Finish(ScoreProcessor score, double? endWallClockMs = null)
        {
            ArgumentNullException.ThrowIfNull(score);
            if (!isRecording || chartHashBytes is null || windowsTicks is null)
                return null;

            if (pauseActive)
                EndPause(endWallClockMs ?? pauseStartWallMs);

            var results = new OrtrResults
            {
                Counts = new[]
                {
                    ClampNonNegativeUlong(score.CountMarvelous),
                    ClampNonNegativeUlong(score.CountPerfect),
                    ClampNonNegativeUlong(score.CountGreat),
                    ClampNonNegativeUlong(score.CountGood),
                    ClampNonNegativeUlong(score.CountBad),
                    ClampNonNegativeUlong(score.CountMiss)
                },
                Score = ClampNonNegativeUlong(score.Score),
                Accuracy = ClampNonNegativeUlong(score.AccuracyE5),
                MaxCombo = ClampNonNegativeUlong(score.MaxCombo)
            };

            return BuildAndResetReplay(results, endWallClockMs);
        }

        /// <summary>
        /// Completes an active VSRG recording session using the authoritative <see cref="VsrgJudgeSummary"/>,
        /// producing a canonical <see cref="OrtrReplay"/> package.
        /// </summary>
        public OrtrReplay? Finish(VsrgJudgeSummary summary, double? endWallClockMs = null)
        {
            ArgumentNullException.ThrowIfNull(summary);
            if (!IsVsrgRecording || chartHashBytes is null || windowsTicks is null || activeKeyCount is null)
                return null;

            var results = new OrtrResults
            {
                Counts = new[]
                {
                    ClampNonNegativeUlong(summary.Marvelous),
                    ClampNonNegativeUlong(summary.Perfect),
                    ClampNonNegativeUlong(summary.Great),
                    ClampNonNegativeUlong(summary.Good),
                    ClampNonNegativeUlong(summary.Bad),
                    ClampNonNegativeUlong(summary.Miss)
                },
                Score = ClampNonNegativeUlong(summary.Score),
                Accuracy = ClampNonNegativeUlong(summary.AccuracyE5),
                MaxCombo = ClampNonNegativeUlong(summary.MaxCombo),
                MineHits = activeRuleset == OrtrReplay.RulesetRhythmJudgeLanes && summary.MineHits > 0 ? (ulong)summary.MineHits : null
            };

            return BuildAndResetReplay(results, endWallClockMs);
        }

        private OrtrReplay BuildAndResetReplay(OrtrResults results, double? endWallClockMs)
        {
            if (pauseActive)
                EndPause(endWallClockMs ?? pauseStartWallMs);

            bool isVsrg = IsVsrgRecording;
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = chartHashBytes!.ToArray(),
                FirstTicks = firstTicks,
                SourceFileSha256 = sourceFileSha256,
                ReadingVersion = readingVersion,
                SourceChart = sourceChart,
                BmsMd5 = bmsMd5,
                ProfileId = profileId,
                MapId = mapId,
                ChartId = chartId,
                ChartName = chartName,
                PlayedAtUnixSeconds = playedAtUnixSeconds,
                GameVersion = gameVersion,
                Ruleset = activeRuleset,
                RulesVersion = activeRulesVersion,
                Mods = new List<string>(mods),
                RatePermille = ratePermille,
                AudioOffsetMs = audioOffsetMs,
                VisualOffsetMs = visualOffsetMs,
                ReleaseOffsetMs = releaseOffsetMs,
                WindowsTicks = windowsTicks!.ToArray(),
                ReleaseWindowsTicks = (releaseWindowsTicks ?? windowsTicks)!.ToArray(),
                RhythmJudgeLevel = activeRhythmJudgeLevel,
                Events = new List<OrtrEvent>(events),
                Results = results,
                Typing = isVsrg ? new List<OrtrTypingInput>() : new List<OrtrTypingInput>(typing),
                Pauses = new List<OrtrPause>(pauses),
                StoryboardVisuals = storyboardVisuals,
                KeyCount = isVsrg ? activeKeyCount : null,
                ScratchMask = isVsrg ? activeScratchMask : null,
                Halves = isVsrg ? activeHalves : null,
                MapLayout = isVsrg ? activeMapLayout : null
            };

            string? finishedPlayerName = recordedPlayerName;
            Discard();
            lastFinishedPlayerName = finishedPlayerName;
            return replay;
        }

        // Where a key event at rawChartTicks goes among the inputs taken so far, recorded or not.
        private long StoredEventTicks(long rawChartTicks)
        {
            long ticks = NotBeforePause(ClampTickRange(rawChartTicks));
            if (hasLastEventTicks && ticks < lastEventTicks)
                ticks = lastEventTicks;
            // Re-judging merges typing before key events on equal raw ticks (docs/formats/ortr.md),
            // so a key event recorded after a typing input never precedes that typing tick.
            if (hasLastTypingTicks && ticks < lastTypingTicks)
                ticks = lastTypingTicks;
            return ticks;
        }

        private long StoredTypingTicks(long rawChartTicks)
        {
            long ticks = NotBeforePause(ClampTickRange(rawChartTicks));
            if (hasLastTypingTicks && ticks < lastTypingTicks)
                ticks = lastTypingTicks;
            // Re-judging merges typing before key events on equal raw ticks (docs/formats/ortr.md),
            // so a typing input recorded after a key event at the same raw tick advances by 1 tick (100 ns).
            if (hasLastEventTicks && ticks <= lastEventTicks)
                ticks = lastEventTicks < OrtrPackage.MaxTimeMagnitudeTicks ? lastEventTicks + 1 : OrtrPackage.MaxTimeMagnitudeTicks;
            return ticks;
        }

        // A pause can settle what was overdue when the clock stopped, and a key handled along with the resume is stamped from
        // before that. pauseStartTicks keeps the last pause's time after the pause is closed.
        private long NotBeforePause(long ticks) =>
            (pauseActive || hasLastPauseTicks) && ticks < pauseStartTicks ? pauseStartTicks : ticks;

        private long ClampMonotonicEventTicks(long rawChartTicks)
        {
            lastEventTicks = StoredEventTicks(rawChartTicks);
            hasLastEventTicks = true;
            return lastEventTicks;
        }

        private long ClampMonotonicTypingTicks(long rawChartTicks)
        {
            lastTypingTicks = StoredTypingTicks(rawChartTicks);
            hasLastTypingTicks = true;
            return lastTypingTicks;
        }

        private static long ClampTickRange(long ticks)
        {
            if (ticks > OrtrPackage.MaxTimeMagnitudeTicks)
                return OrtrPackage.MaxTimeMagnitudeTicks;
            if (ticks < -OrtrPackage.MaxTimeMagnitudeTicks)
                return -OrtrPackage.MaxTimeMagnitudeTicks;
            return ticks;
        }

        private static ulong ClampNonNegativeUlong(long value) => value > 0 ? (ulong)value : 0UL;

        private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

        private static string? NormalizeProfileIdOrNull(string? value)
        {
            string normalized = SkinManager.NormalizeProfileId(value);
            return normalized.Length == 0 ? null : normalized;
        }

        private static string? NormalizePlayerOrNull(string? playerName)
        {
            string normalized = SkinManager.NormalizePlayerName(playerName);
            return normalized.Length == 0 ? null : normalized;
        }

        private static bool TryBuildModList(
            IEnumerable<string>? activeModIds,
            double? odOverride,
            out List<string> result,
            int? randomSeed = null)
        {
            result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string? odTag = odOverride is double od && double.IsFinite(od) ? FormatOdOverrideMod(od) : null;
            string? randomTag = randomSeed is int seed ? VsrgChartTransforms.FormatRandomModId(seed) : null;
            const string randomPrefix = VsrgModIds.Random + "=";
            bool odAdded = false;
            bool randomAdded = false;

            if (activeModIds is not null)
            {
                foreach (string rawId in activeModIds)
                {
                    if (string.IsNullOrWhiteSpace(rawId))
                        continue;

                    string id = rawId.Trim();
                    if (string.Equals(id, AutoplayModId, StringComparison.OrdinalIgnoreCase))
                        return false;

                    if (PlaybackSpeed.IsSpeedModName(id))
                        continue;

                    if (string.Equals(id, OdOverrideMod.Id, StringComparison.Ordinal)
                        || id.StartsWith(OdOverrideModPrefix, StringComparison.Ordinal))
                    {
                        if (odTag is not null && !odAdded && seen.Add(odTag))
                        {
                            result.Add(odTag);
                            odAdded = true;
                        }
                        continue;
                    }

                    if (randomTag is not null
                        && (string.Equals(id, VsrgModIds.Random, StringComparison.OrdinalIgnoreCase)
                            || id.StartsWith(randomPrefix, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!randomAdded && seen.Add(randomTag))
                        {
                            result.Add(randomTag);
                            randomAdded = true;
                        }
                        continue;
                    }

                    if (seen.Add(id))
                        result.Add(id);
                }
            }

            if (odTag is not null && !odAdded && seen.Add(odTag))
                result.Add(odTag);

            if (randomTag is not null && !randomAdded && seen.Add(randomTag))
                result.Add(randomTag);

            return true;
        }

        private static void ValidateOffsetProducts(int ratePermille, int audioOffsetMs, int visualOffsetMs, int releaseOffsetMs)
        {
            Int128 r10 = (Int128)ratePermille * 10;
            CheckSigned64((Int128)InputTiming.FreeTypingQuietMs * r10, "500 * ratePermille * 10");
            CheckSigned64((Int128)audioOffsetMs * r10, "audioOffset * ratePermille * 10");
            CheckSigned64((Int128)visualOffsetMs * r10, "visualOffset * ratePermille * 10");
            CheckSigned64((Int128)releaseOffsetMs * r10, "releaseOffset * ratePermille * 10");
            CheckSigned64(((Int128)audioOffsetMs + releaseOffsetMs) * r10, "(audioOffset + releaseOffset) * ratePermille * 10");
        }

        private static void CheckSigned64(Int128 value, string expression)
        {
            if (value < long.MinValue || value > long.MaxValue)
                throw new OverflowException($"ERR_REPLAY_RECORDER_OFFSET_OVERFLOW: {expression} overflows signed 64-bit integer.");
        }
    }
}
