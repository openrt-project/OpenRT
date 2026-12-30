using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Replay
{
    /// <summary>
    /// Compiles an <see cref="OrtrReplay"/> (supported Typing rulesets 0 and 4, or VSRG rulesets 2/3/5) into a deterministic
    /// chronological tick stream and drives <see cref="PlayfieldDrawable"/> or VSRG column callbacks frame-by-frame
    /// with zero floating-point drift.
    /// </summary>
    public sealed class ReplayPlayer
    {
        private enum ReplayStepKind : byte
        {
            Typing = 0,
            Press = 1,
            Release = 2
        }

        private readonly record struct CompiledStep(
            long RawTicks,
            long JudgedPressTicks,
            long JudgedReleaseTicks,
            ReplayStepKind Kind,
            byte Column,
            string KeyName,
            OrtrTypingKind TypingKind,
            int CharScalar,
            bool IsPaused,
            long PausedAtJudgedTicks);

        private const double MaxRepresentableTimeMs = 900_000_000_000_000.0;

        private readonly CompiledStep[] steps;
        private readonly OrtrPause[] vsrgPauses;
        private readonly long pressOffsetTicks;
        private readonly string playerName;
        private int nextStepIndex;
        private int vsrgPauseIndex;
        private bool vsrgPauseOpen;
        private bool isFlushed;

        public ReplayPlayer(OrtrReplay replay, string? displayPlayerName = null)
        {
            ArgumentNullException.ThrowIfNull(replay);

            if (replay.Origin != OrtrReplay.OriginOpenRt)
            {
                throw new InvalidDataException(
                    $"ERR_ORTR_FIELD_INVALID: origin must be 0, found {replay.Origin}.");
            }

            bool isTyping = (replay.Ruleset == OrtrReplay.RulesetOpenRt
                    && OrtrPackage.IsSupportedRulesVersion(replay.Ruleset, replay.RulesVersion))
                || (replay.Ruleset == OrtrReplay.RulesetRhythmJudgeTyping
                    && OrtrPackage.IsSupportedRulesVersion(replay.Ruleset, replay.RulesVersion));
            IVsrgRuleset? vsrgRuleset = VsrgRulesetRegistry.TryGet(replay.Ruleset, out var registered)
                && string.Equals(replay.RulesVersion, registered.RulesVersion, StringComparison.Ordinal)
                    ? registered
                    : null;
            bool isVsrg = vsrgRuleset != null;

            if (!isTyping && !isVsrg)
            {
                throw new NotSupportedException(
                    $"ERR_ORTR_RULESET_UNSUPPORTED: cannot play ruleset {replay.Ruleset} version '{replay.RulesVersion}'; only supported dated versions of rulesets 0, 2, 3, 4 and 5 are playable.");
            }

            int keyCount = FormatKeys.KeyCount;
            ulong scratchMask = 0UL;
            if (isVsrg)
            {
                if (replay.KeyCount is not int kc || !FormatKeys.IsValidVsrgKeyCount(kc))
                {
                    throw new InvalidDataException(
                        $"ERR_ORTR_FIELD_INVALID: VSRG replay requires keyCount in {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}.");
                }
                keyCount = kc;
                scratchMask = replay.ScratchMask ?? 0UL;
                ulong validMask = (1UL << keyCount) - 1UL;
                if ((scratchMask & ~validMask) != 0UL)
                {
                    throw new InvalidDataException(
                        $"ERR_ORTR_FIELD_INVALID: scratchMask 0x{scratchMask:X} has bits outside 0..{keyCount - 1}.");
                }
            }

            if (replay.RatePermille == 0 || replay.RatePermille > int.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ratePermille {replay.RatePermille} is outside valid Int32 range.");

            if (replay.AudioOffsetMs < int.MinValue || replay.AudioOffsetMs > int.MaxValue ||
                replay.ReleaseOffsetMs < int.MinValue || replay.ReleaseOffsetMs > int.MaxValue)
            {
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: audioOffset/releaseOffset exceeds Int32 range.");
            }

            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            int ratePermille = (int)replay.RatePermille;
            TickJudgeWindows windows;
            if (replay.WindowsTicks is { Length: 6 } w)
            {
                for (int i = 0; i < 6; i++)
                {
                    if (w[i] < 0 || w[i] > OrtrPackage.MaxTimeMagnitudeTicks)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: windows[{i}] must be in 0..{OrtrPackage.MaxTimeMagnitudeTicks}.");
                    if (i > 0 && w[i] < w[i - 1])
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: windows must be non-decreasing.");
                }
                windows = new TickJudgeWindows(w[0], w[1], w[2], w[3], w[4], w[5]);
                windows.Validate();
            }
            else if (vsrgRuleset != null)
            {
                windows = vsrgRuleset.WindowsFor(new VsrgJudgeConfig(keyCount, scratchMask, ratePermille));
            }
            else
            {
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: ruleset {replay.Ruleset} replay requires 6 hit windows.");
            }

            TickJudgeWindows releaseWindows;
            if (replay.ReleaseWindowsTicks is { Length: 6 } rw)
            {
                for (int i = 0; i < 6; i++)
                {
                    if (rw[i] < 0 || rw[i] > OrtrPackage.MaxTimeMagnitudeTicks)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: releaseWindows[{i}] must be in 0..{OrtrPackage.MaxTimeMagnitudeTicks}.");
                    if (i > 0 && rw[i] < rw[i - 1])
                        throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows must be non-decreasing.");
                }
                releaseWindows = new TickJudgeWindows(rw[0], rw[1], rw[2], rw[3], rw[4], rw[5]);
                releaseWindows.Validate();
            }
            else if (replay.IsRhythmJudgeRuleset)
            {
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: releaseWindows is required for Rhythm Judge replay.");
            }
            else if (vsrgRuleset != null)
            {
                releaseWindows = vsrgRuleset.ReleaseWindowsFor(new VsrgJudgeConfig(keyCount, scratchMask, ratePermille));
            }
            else
            {
                releaseWindows = OfficialRtRules.IsOfficialRtWindows(windows)
                    ? OfficialRtRules.ScaleReleaseWindows(windows)
                    : windows;
            }

            Int128 r10 = (Int128)ratePermille * 10;
            pressOffsetTicks = (long)((Int128)replay.AudioOffsetMs * r10);
            long releaseOffsetTotalTicks = (long)(((Int128)replay.AudioOffsetMs + replay.ReleaseOffsetMs) * r10);

            Replay = replay;
            IsVsrg = isVsrg;
            KeyCount = keyCount;
            ScratchMask = scratchMask;
            RatePermille = ratePermille;
            PlaybackRate = PlaybackSpeed.ToRate(ratePermille);
            Windows = windows;
            ReleaseWindows = releaseWindows;
            // Pitch is not stored in replays; replay playback uses the default pitch behavior (keep pitch).
            PreservesPitch = PlaybackSpeed.DefaultPreservePitch;
            HasHiddenMod = ContainsHiddenMod(replay.Mods);
            playerName = SkinManager.NormalizePlayerName(displayPlayerName);

            steps = CompileSteps(replay, isVsrg, keyCount, pressOffsetTicks, releaseOffsetTotalTicks);
            vsrgPauses = isVsrg && replay.Pauses is { Count: > 0 } p ? p.ToArray() : Array.Empty<OrtrPause>();
        }

        public OrtrReplay Replay { get; }
        public bool IsVsrg { get; }
        public ulong Ruleset => Replay.Ruleset;
        public int KeyCount { get; }
        public ulong ScratchMask { get; }
        public int RatePermille { get; }
        public double PlaybackRate { get; }
        public bool PreservesPitch { get; }
        public bool HasHiddenMod { get; }
        public TickJudgeWindows Windows { get; }
        public TickJudgeWindows ReleaseWindows { get; }
        /// <summary>The badge of the watched replay, with who made it.</summary>
        public string BadgeText => BadgeWith(null);

        /// <summary>The badge with the rules the play is judged by, or without them when <paramref name="rules"/> is null.</summary>
        public string BadgeWith(string? rules) =>
            playerName.Length == 0
                ? rules == null ? Texts.Play.ReplayBadge() : Texts.Play.ReplayBadgeRules(rules)
                : rules == null ? Texts.Play.ReplayBadgePlayer(playerName) : Texts.Play.ReplayBadgeBoth(playerName, rules);

        public int TotalEventCount => steps.Length;
        public int ConsumedEventCount => nextStepIndex;
        public bool IsFinished => isFlushed || nextStepIndex >= steps.Length;

        /// <summary>Rewinds playback to the first compiled event without reallocating the compiled stream.</summary>
        public void Reset()
        {
            nextStepIndex = 0;
            vsrgPauseIndex = 0;
            vsrgPauseOpen = false;
            isFlushed = false;
        }

        /// <summary>
        /// Dispatches all compiled typing and key events whose raw chart tick is at or before <paramref name="chartTimeMs"/>,
        /// then advances <paramref name="playfield"/>'s <see cref="TickJudge"/> to the frame's exact judged press tick.
        /// </summary>
        public void AdvanceTo(double chartTimeMs, PlayfieldDrawable playfield)
        {
            ArgumentNullException.ThrowIfNull(playfield);
            if (IsVsrg)
                throw new InvalidOperationException("ERR_REPLAY_MODE_MISMATCH: VSRG replays must be advanced via column callbacks, not PlayfieldDrawable.");
            if (isFlushed || double.IsNaN(chartTimeMs) || chartTimeMs <= -MaxRepresentableTimeMs)
                return;
            if (chartTimeMs >= MaxRepresentableTimeMs)
            {
                FlushRemaining(playfield);
                return;
            }

            long frameRawTicks = InputTiming.MillisecondsToTicks(chartTimeMs);
            while (nextStepIndex < steps.Length && steps[nextStepIndex].RawTicks <= frameRawTicks)
            {
                DispatchStep(in steps[nextStepIndex++], playfield);
            }

            long frameJudgedTicks = ClampInt128ToLong((Int128)frameRawTicks - pressOffsetTicks);
            playfield.AdvanceReplayTicks(frameJudgedTicks);
        }

        /// <summary>
        /// Dispatches all compiled VSRG column events whose raw chart tick is at or before <paramref name="chartTimeMs"/>
        /// through <paramref name="onColumnEvent"/> <c>(column, rawChartTicks, isPress)</c>, honoring recorded pause slices
        /// identically to <see cref="OrtrPackage.RejudgeVsrg(OrtrReplay, BeatmapDifficulty, double?)"/>.
        /// </summary>
        public void AdvanceTo(
            double chartTimeMs,
            Action<byte, long, bool> onColumnEvent,
            Action<long>? onPause = null,
            Action<long>? onResume = null,
            Action<long>? onAdvance = null)
        {
            ArgumentNullException.ThrowIfNull(onColumnEvent);
            if (!IsVsrg)
                throw new InvalidOperationException("ERR_REPLAY_MODE_MISMATCH: Typing replays must be advanced via PlayfieldDrawable.");
            if (isFlushed || double.IsNaN(chartTimeMs) || chartTimeMs <= -MaxRepresentableTimeMs)
                return;
            if (chartTimeMs >= MaxRepresentableTimeMs)
            {
                FlushRemaining(onColumnEvent, onPause, onResume);
                return;
            }

            long frameRawTicks = InputTiming.MillisecondsToTicks(chartTimeMs);
            while (nextStepIndex < steps.Length && steps[nextStepIndex].RawTicks <= frameRawTicks)
            {
                DispatchVsrgStep(nextStepIndex, onColumnEvent, onPause, onResume);
                nextStepIndex++;
            }

            if (!vsrgPauseOpen)
                onAdvance?.Invoke(frameRawTicks);
        }

        /// <summary>
        /// Dispatches any remaining compiled events and drains all unsettled notes, typing sections, and suspended holds
        /// chronologically to match step 5 of <c>docs/formats/ortr.md</c>.
        /// </summary>
        public void FlushRemaining(PlayfieldDrawable playfield)
        {
            ArgumentNullException.ThrowIfNull(playfield);
            if (IsVsrg)
                throw new InvalidOperationException("ERR_REPLAY_MODE_MISMATCH: VSRG replays must be flushed via column callbacks, not PlayfieldDrawable.");
            while (nextStepIndex < steps.Length)
            {
                DispatchStep(in steps[nextStepIndex++], playfield);
            }
            playfield.DrainReplayRemaining();
            isFlushed = true;
        }

        /// <summary>
        /// Dispatches any remaining VSRG column events, closes any open pause slice, and invokes
        /// <paramref name="onFinish"/> if provided.
        /// </summary>
        public void FlushRemaining(
            Action<byte, long, bool> onColumnEvent,
            Action<long>? onPause = null,
            Action<long>? onResume = null,
            Action? onFinish = null)
        {
            ArgumentNullException.ThrowIfNull(onColumnEvent);
            if (!IsVsrg)
                throw new InvalidOperationException("ERR_REPLAY_MODE_MISMATCH: Typing replays must be flushed via PlayfieldDrawable.");
            while (nextStepIndex < steps.Length)
            {
                DispatchVsrgStep(nextStepIndex, onColumnEvent, onPause, onResume);
                nextStepIndex++;
            }

            if (vsrgPauseOpen && vsrgPauseIndex < vsrgPauses.Length)
            {
                onResume?.Invoke(vsrgPauses[vsrgPauseIndex].TimeTicks);
                vsrgPauseOpen = false;
            }

            onFinish?.Invoke();
            isFlushed = true;
        }

        private void DispatchVsrgStep(
            int eventIndex,
            Action<byte, long, bool> onColumnEvent,
            Action<long>? onPause,
            Action<long>? onResume)
        {
            while (vsrgPauseIndex < vsrgPauses.Length && eventIndex >= vsrgPauses[vsrgPauseIndex].EndEventIndex)
            {
                if (vsrgPauseOpen)
                {
                    onResume?.Invoke(vsrgPauses[vsrgPauseIndex].TimeTicks);
                    vsrgPauseOpen = false;
                }
                vsrgPauseIndex++;
            }

            if (!vsrgPauseOpen && vsrgPauseIndex < vsrgPauses.Length
                && eventIndex >= vsrgPauses[vsrgPauseIndex].StartEventIndex
                && eventIndex < vsrgPauses[vsrgPauseIndex].EndEventIndex)
            {
                onPause?.Invoke(vsrgPauses[vsrgPauseIndex].TimeTicks);
                vsrgPauseOpen = true;
            }

            ref readonly CompiledStep step = ref steps[eventIndex];
            onColumnEvent(step.Column, step.RawTicks, step.Kind == ReplayStepKind.Press);

            if (vsrgPauseOpen && vsrgPauseIndex < vsrgPauses.Length && eventIndex + 1 >= vsrgPauses[vsrgPauseIndex].EndEventIndex)
            {
                onResume?.Invoke(vsrgPauses[vsrgPauseIndex].TimeTicks);
                vsrgPauseOpen = false;
                vsrgPauseIndex++;
            }
        }

        private static void DispatchStep(in CompiledStep step, PlayfieldDrawable playfield)
        {
            switch (step.Kind)
            {
                case ReplayStepKind.Typing:
                    playfield.HandleReplayTyping(step.TypingKind, step.CharScalar, step.JudgedPressTicks);
                    break;
                case ReplayStepKind.Press:
                    playfield.HandleReplayPress(step.KeyName, step.JudgedPressTicks);
                    break;
                case ReplayStepKind.Release:
                    playfield.HandleReplayRelease(
                        step.KeyName,
                        step.JudgedPressTicks,
                        step.JudgedReleaseTicks,
                        step.IsPaused,
                        step.PausedAtJudgedTicks);
                    break;
            }
        }

        private static CompiledStep[] CompileSteps(OrtrReplay replay, bool isVsrg, int keyCount, long pressOffset, long releaseOffsetTotal)
        {
            var events = replay.Events ?? new List<OrtrEvent>();
            var typing = isVsrg ? new List<OrtrTypingInput>() : (replay.Typing ?? new List<OrtrTypingInput>());
            var pauses = replay.Pauses ?? new List<OrtrPause>();

            int prevEnd = 0;
            for (int p = 0; p < pauses.Count; p++)
            {
                var pause = pauses[p];
                ValidateTickRange(pause.TimeTicks, $"pauses[{p}].time", "ERR_ORTR_PAUSES_INVALID");
                if (p > 0 && pause.TimeTicks < pauses[p - 1].TimeTicks)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}].time precedes previous pause.");
                if (pause.StartEventIndex < 0 || pause.EndEventIndex < pause.StartEventIndex || pause.EndEventIndex > events.Count)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] event slice [{pause.StartEventIndex}, {pause.EndEventIndex}) is outside [0, {events.Count}].");
                if (p > 0 && pause.StartEventIndex < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] overlaps previous pause.");
                prevEnd = pause.EndEventIndex;
            }

            int maxKey = isVsrg ? keyCount - 1 : FormatKeys.KeyCount - 1;
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                ValidateTickRange(ev.TimeTicks, $"events[{i}].time", "ERR_ORTR_EVENTS_INVALID");
                if (i > 0 && ev.TimeTicks < events[i - 1].TimeTicks)
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].time precedes previous event.");
                if (ev.Key > maxKey)
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {ev.Key} must be 0..{maxKey}.");
                if (ev.Kind is not (OrtrEventKind.Press or OrtrEventKind.Release))
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].kind {(byte)ev.Kind} must be 0 or 1.");
            }

            for (int i = 0; i < typing.Count; i++)
            {
                var t = typing[i];
                ValidateTickRange(t.TimeTicks, $"typing[{i}].time", "ERR_ORTR_TYPING_INVALID");
                if (i > 0 && t.TimeTicks < typing[i - 1].TimeTicks)
                    throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing[{i}].time precedes previous typing input.");
                if (t.Kind is not (OrtrTypingKind.Char or OrtrTypingKind.Backspace or OrtrTypingKind.FreeToggle))
                    throw new InvalidDataException($"ERR_ORTR_TYPING_INVALID: typing[{i}].kind {(byte)t.Kind} must be 0..2.");
            }

            int total = checked(events.Count + typing.Count);
            if (total == 0)
                return Array.Empty<CompiledStep>();

            var compiled = new CompiledStep[total];
            int ti = 0;
            int ki = 0;
            int pauseIndex = 0;
            int writePos = 0;

            while (ti < typing.Count || ki < events.Count)
            {
                // Typing inputs take precedence over key events at identical raw ticks (docs/formats/ortr.md step 4).
                bool takeTyping = ti < typing.Count && (ki >= events.Count || typing[ti].TimeTicks <= events[ki].TimeTicks);
                if (takeTyping)
                {
                    var te = typing[ti++];
                    long judgedPress = CheckedSubtract(te.TimeTicks, pressOffset);
                    compiled[writePos++] = new CompiledStep(
                        te.TimeTicks,
                        judgedPress,
                        judgedPress,
                        ReplayStepKind.Typing,
                        0,
                        "",
                        te.Kind,
                        te.CharScalar,
                        IsPaused: false,
                        PausedAtJudgedTicks: 0L);
                }
                else
                {
                    int eventIdx = ki++;
                    while (pauseIndex < pauses.Count && eventIdx >= pauses[pauseIndex].EndEventIndex)
                        pauseIndex++;

                    bool isPaused = pauseIndex < pauses.Count
                        && eventIdx >= pauses[pauseIndex].StartEventIndex
                        && eventIdx < pauses[pauseIndex].EndEventIndex;
                    long pausedAtJudged = isPaused
                        ? CheckedSubtract(pauses[pauseIndex].TimeTicks, pressOffset)
                        : 0L;

                    var ev = events[eventIdx];
                    long judgedPress = CheckedSubtract(ev.TimeTicks, pressOffset);
                    long judgedRelease = ev.Kind == OrtrEventKind.Release
                        ? CheckedSubtract(ev.TimeTicks, releaseOffsetTotal)
                        : judgedPress;
                    compiled[writePos++] = new CompiledStep(
                        ev.TimeTicks,
                        judgedPress,
                        judgedRelease,
                        ev.Kind == OrtrEventKind.Release ? ReplayStepKind.Release : ReplayStepKind.Press,
                        ev.Key,
                        isVsrg ? "" : FormatKeys.ToPlayfieldKey(ev.Key),
                        OrtrTypingKind.Char,
                        0,
                        isPaused,
                        pausedAtJudged);
                }
            }

            return compiled;
        }

        private static bool ContainsHiddenMod(IReadOnlyList<string>? mods)
        {
            if (mods == null) return false;
            for (int i = 0; i < mods.Count; i++)
            {
                string? raw = mods[i];
                if (string.IsNullOrEmpty(raw)) continue;
                var normalised = new StringBuilder(raw.Length);
                foreach (char c in raw)
                {
                    if (c is '-' or '_' || char.IsWhiteSpace(c)) continue;
                    normalised.Append(char.ToLowerInvariant(c));
                }
                if (normalised.ToString() is "hidden" or "hd")
                    return true;
            }
            return false;
        }

        private static void ValidateOffsetProducts(ulong ratePermille, long audioOffset, long visualOffset, long releaseOffset)
        {
            Int128 r10 = (Int128)ratePermille * 10;
            CheckSigned64Product((Int128)InputTiming.FreeTypingQuietMs * r10, "500 * ratePermille * 10");
            CheckSigned64Product((Int128)audioOffset * r10, "audioOffset * ratePermille * 10");
            CheckSigned64Product((Int128)visualOffset * r10, "visualOffset * ratePermille * 10");
            CheckSigned64Product((Int128)releaseOffset * r10, "releaseOffset * ratePermille * 10");
            CheckSigned64Product(((Int128)audioOffset + releaseOffset) * r10, "(audioOffset + releaseOffset) * ratePermille * 10");
        }

        private static void CheckSigned64Product(Int128 value, string expression)
        {
            if (value < long.MinValue || value > long.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {expression} overflows signed 64-bit integer.");
        }

        private static void ValidateTickRange(long ticks, string fieldName, string errorCode)
        {
            if (ticks < -OrtrPackage.MaxTimeMagnitudeTicks || ticks > OrtrPackage.MaxTimeMagnitudeTicks)
                throw new InvalidDataException($"{errorCode}: {fieldName} exceeds allowed tick range +/-{OrtrPackage.MaxTimeMagnitudeTicks}.");
        }

        private static long CheckedSubtract(long rawTicks, long offsetTicks)
        {
            Int128 diff = (Int128)rawTicks - offsetTicks;
            if (diff < long.MinValue || diff > long.MaxValue)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: judged tick overflow during replay compilation.");
            return (long)diff;
        }

        private static long ClampInt128ToLong(Int128 value) =>
            value > long.MaxValue ? long.MaxValue : value < long.MinValue ? long.MinValue : (long)value;
    }
}
