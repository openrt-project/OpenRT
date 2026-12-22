using System;
using System.Collections.Generic;
using OpenRT.Formats;

namespace OpenRT.Storyboards
{
    /// <summary>
    /// Compiles an <see cref="OrtbStoryboard"/> once into flat sorted channel tracks and bitmask-indexed
    /// reactions, then evaluates any song time into a reusable <see cref="StoryboardFrameState"/> with zero
    /// per-frame heap allocations (<c>docs/formats/ortb.md</c>).
    /// </summary>
    public sealed class StoryboardEvaluator
    {
        private const int TriggerCount = 7;

        private readonly record struct ChannelKey(OrtbTargetKind TargetKind, int TargetIndex, OrtbChannel Channel);

        private readonly record struct RawKeyframe(
            long StartTicks,
            long DurationTicks,
            long? Value,
            OrtbEase Ease,
            int TrackOrder,
            int KeyframeOrder);

        private readonly struct CompiledNumericSetKeyframe
        {
            public readonly long StartTicks;
            public readonly long DurationTicks;
            public readonly double StartValue;
            public readonly double EndValue;
            public readonly OrtbEase Ease;

            public CompiledNumericSetKeyframe(long startTicks, long durationTicks, double startValue, double endValue, OrtbEase ease)
            {
                StartTicks = startTicks;
                DurationTicks = durationTicks;
                StartValue = startValue;
                EndValue = endValue;
                Ease = ease;
            }
        }

        private readonly struct CompiledColorSetKeyframe
        {
            public readonly long StartTicks;
            public readonly long DurationTicks;
            public readonly OrtbColorState StartColor;
            public readonly OrtbColorState EndColor;
            public readonly OrtbEase Ease;

            public CompiledColorSetKeyframe(long startTicks, long durationTicks, OrtbColorState startColor, OrtbColorState endColor, OrtbEase ease)
            {
                StartTicks = startTicks;
                DurationTicks = durationTicks;
                StartColor = startColor;
                EndColor = endColor;
                Ease = ease;
            }
        }

        private readonly struct CompiledAddActiveKeyframe
        {
            public readonly long StartTicks;
            public readonly long EndTicks;
            public readonly long DurationTicks;
            public readonly double Amount;
            public readonly OrtbEase Ease;

            public CompiledAddActiveKeyframe(long startTicks, long endTicks, long durationTicks, double amount, OrtbEase ease)
            {
                StartTicks = startTicks;
                EndTicks = endTicks;
                DurationTicks = durationTicks;
                Amount = amount;
                Ease = ease;
            }
        }

        private readonly struct CompiledAddTrack
        {
            public static readonly CompiledAddTrack Empty = new(
                Array.Empty<long>(),
                Array.Empty<double>(),
                Array.Empty<CompiledAddActiveKeyframe>(),
                Array.Empty<long>());

            public readonly long[] EndTicksSorted;
            public readonly double[] CompletedPrefixSums;
            public readonly CompiledAddActiveKeyframe[] ActiveCandidates;
            public readonly long[] TreeMaxEnd;

            public CompiledAddTrack(
                long[] endTicksSorted,
                double[] completedPrefixSums,
                CompiledAddActiveKeyframe[] activeCandidates,
                long[] treeMaxEnd)
            {
                EndTicksSorted = endTicksSorted;
                CompletedPrefixSums = completedPrefixSums;
                ActiveCandidates = activeCandidates;
                TreeMaxEnd = treeMaxEnd;
            }

            public bool HasKeyframes => EndTicksSorted.Length > 0;

            public double Evaluate(long songTimeTicks)
            {
                if (EndTicksSorted.Length == 0)
                    return 0.0;

                int completed = UpperBound(EndTicksSorted, songTimeTicks);
                double sum = CompletedPrefixSums[completed];
                if (ActiveCandidates.Length > 0)
                    sum += SumActive(0, ActiveCandidates.Length - 1, songTimeTicks);
                return sum;
            }

            private double SumActive(int lo, int hi, long t)
            {
                if (lo > hi)
                    return 0.0;

                int mid = lo + ((hi - lo) >> 1);
                // Every interval in this subtree has ended at or before t; its full amount is already in CompletedPrefixSums.
                if (TreeMaxEnd[mid] <= t)
                    return 0.0;

                double sum = 0.0;
                ref readonly CompiledAddActiveKeyframe kf = ref ActiveCandidates[mid];
                if (kf.StartTicks <= t)
                {
                    if (kf.EndTicks > t)
                    {
                        double p = StoryboardEasing.ComputeProgress(t, kf.StartTicks, kf.DurationTicks);
                        sum += kf.Amount * StoryboardEasing.Evaluate(kf.Ease, p);
                    }
                    sum += SumActive(lo, mid - 1, t);
                    sum += SumActive(mid + 1, hi, t);
                }
                else
                {
                    sum += SumActive(lo, mid - 1, t);
                }
                return sum;
            }
        }

        private sealed class CompiledNumericChannel
        {
            public readonly OrtbTargetKind TargetKind;
            public readonly int TargetIndex;
            public readonly OrtbChannel Channel;
            public readonly double DefaultValue;
            public readonly bool HasDefault;
            public readonly double MinValue;
            public readonly double MaxValue;
            public readonly bool ClampMin;
            public readonly bool ClampMax;
            public readonly CompiledNumericSetKeyframe[] SetKeyframes;
            public readonly CompiledAddTrack AddTrack;

            public CompiledNumericChannel(
                ChannelKey key,
                OrtbChannelInfo info,
                CompiledNumericSetKeyframe[] setKeyframes,
                CompiledAddTrack addTrack)
            {
                TargetKind = key.TargetKind;
                TargetIndex = key.TargetIndex;
                Channel = key.Channel;
                HasDefault = info.DefaultValue.HasValue;
                DefaultValue = info.DefaultValue ?? 0L;
                ClampMin = info.MinValue != long.MinValue;
                ClampMax = info.MaxValue != long.MaxValue;
                MinValue = info.MinValue;
                MaxValue = info.MaxValue;
                SetKeyframes = setKeyframes;
                AddTrack = addTrack;
            }
        }

        private sealed class CompiledColorChannel
        {
            public readonly OrtbTargetKind TargetKind;
            public readonly int TargetIndex;
            public readonly OrtbChannel Channel;
            public readonly CompiledColorSetKeyframe[] SetKeyframes;

            public CompiledColorChannel(ChannelKey key, CompiledColorSetKeyframe[] setKeyframes)
            {
                TargetKind = key.TargetKind;
                TargetIndex = key.TargetIndex;
                Channel = key.Channel;
                SetKeyframes = setKeyframes;
            }
        }

        private readonly struct CompiledObjectSpan
        {
            public readonly long StartTicks;
            public readonly long EndTicks;
            public readonly bool IsKnown;

            public CompiledObjectSpan(long startTicks, long endTicks, bool isKnown)
            {
                StartTicks = startTicks;
                EndTicks = endTicks;
                IsKnown = isKnown;
            }
        }

        private sealed class CompiledEffect
        {
            public readonly bool IsColor;
            public readonly bool IsEventKey;
            public readonly long Amount;
            public readonly long AttackTicks;
            public readonly long HoldTicks;
            public readonly long ReleaseTicks;
            public readonly long TotalDurationTicks;
            public readonly OrtbEase Ease;
            public readonly int[] SlotIds;

            public CompiledEffect(
                bool isColor,
                bool isEventKey,
                long amount,
                long attackTicks,
                long holdTicks,
                long releaseTicks,
                OrtbEase ease,
                int[] slotIds)
            {
                IsColor = isColor;
                IsEventKey = isEventKey;
                Amount = amount;
                AttackTicks = attackTicks;
                HoldTicks = holdTicks;
                ReleaseTicks = releaseTicks;
                TotalDurationTicks = SafeAdd(SafeAdd(attackTicks, holdTicks), releaseTicks);
                Ease = ease;
                SlotIds = slotIds;
            }
        }

        private sealed class CompiledReaction
        {
            public readonly OrtbTrigger Trigger;
            public readonly bool HasKeyFilter;
            public readonly ulong KeyMask;
            public readonly bool HasNoteTypeFilter;
            public readonly byte NoteTypeMask;
            public readonly bool HasJudgmentFilter;
            public readonly byte JudgmentMask;
            public readonly bool HasFrom;
            public readonly long FromTicks;
            public readonly bool HasUntil;
            public readonly long UntilTicks;
            public readonly long MaxEffectDurationTicks;
            public readonly CompiledEffect[] Effects;

            public CompiledReaction(
                OrtbTrigger trigger,
                bool hasKeyFilter,
                ulong keyMask,
                bool hasNoteTypeFilter,
                byte noteTypeMask,
                bool hasJudgmentFilter,
                byte judgmentMask,
                bool hasFrom,
                long fromTicks,
                bool hasUntil,
                long untilTicks,
                long maxEffectDurationTicks,
                CompiledEffect[] effects)
            {
                Trigger = trigger;
                HasKeyFilter = hasKeyFilter;
                KeyMask = keyMask;
                HasNoteTypeFilter = hasNoteTypeFilter;
                NoteTypeMask = noteTypeMask;
                HasJudgmentFilter = hasJudgmentFilter;
                JudgmentMask = judgmentMask;
                HasFrom = hasFrom;
                FromTicks = fromTicks;
                HasUntil = hasUntil;
                UntilTicks = untilTicks;
                MaxEffectDurationTicks = maxEffectDurationTicks;
                Effects = effects;
            }
        }

        private readonly CompiledObjectSpan[] objectSpans;
        private readonly CompiledNumericChannel[] numericChannels;
        private readonly CompiledColorChannel[] colorChannels;
        private readonly CompiledReaction[][] reactionsByTrigger;
        private readonly long[] maxDurationByTrigger;
        private readonly long maxChartReactionDuration;
        private readonly long maxLiveReactionDuration;

        public int TypingSectionCount { get; }
        public int ObjectCount => objectSpans.Length;
        public int ActiveNumericChannelCount => numericChannels.Length;
        public int ActiveColorChannelCount => colorChannels.Length;

        /// <summary>
        /// Compiles <paramref name="storyboard"/> into flat sorted tracks and bitmask-indexed reactions.
        /// Pass the chart's typing section count in <paramref name="typingSectionCount"/> so wildcard
        /// <c>[typing]</c> targets expand to every section; when omitted, the count is inferred from explicit typing targets.
        /// </summary>
        public StoryboardEvaluator(OrtbStoryboard storyboard, int? typingSectionCount = null)
        {
            ArgumentNullException.ThrowIfNull(storyboard);

            TypingSectionCount = ResolveTypingSectionCount(storyboard, typingSectionCount);
            int objCount = storyboard.Objects?.Count ?? 0;
            objectSpans = objCount == 0 ? Array.Empty<CompiledObjectSpan>() : new CompiledObjectSpan[objCount];
            for (int i = 0; i < objCount; i++)
            {
                OrtbObject obj = storyboard.Objects![i];
                objectSpans[i] = new CompiledObjectSpan(obj.StartTicks, obj.EndTicks, !obj.IsUnknown);
            }

            var numericSetRaw = new Dictionary<ChannelKey, List<RawKeyframe>>();
            var numericAddRaw = new Dictionary<ChannelKey, List<RawKeyframe>>();
            var colorSetRaw = new Dictionary<ChannelKey, List<RawKeyframe>>();

            var numericSlotMap = new Dictionary<ChannelKey, int>();
            var numericKeys = new List<ChannelKey>();
            var colorSlotMap = new Dictionary<ChannelKey, int>();
            var colorKeys = new List<ChannelKey>();

            CollectTracks(
                storyboard,
                numericSetRaw,
                numericAddRaw,
                colorSetRaw,
                numericSlotMap,
                numericKeys,
                colorSlotMap,
                colorKeys);

            reactionsByTrigger = CompileReactions(
                storyboard,
                numericSlotMap,
                numericKeys,
                colorSlotMap,
                colorKeys,
                out maxDurationByTrigger,
                out maxChartReactionDuration,
                out maxLiveReactionDuration);

            numericChannels = CompileNumericChannels(numericKeys, numericSetRaw, numericAddRaw);
            colorChannels = CompileColorChannels(colorKeys, colorSetRaw);
        }

        /// <summary>Allocates a reusable <see cref="StoryboardFrameState"/> sized for this storyboard.</summary>
        public StoryboardFrameState CreateFrameState() =>
            new(TypingSectionCount, ObjectCount, numericChannels.Length, colorChannels.Length);

        /// <summary>
        /// Evaluates the storyboard at <paramref name="songTimeTicks"/> as a pure function of time and
        /// <paramref name="log"/>, writing all channels and object visibility into <paramref name="state"/>
        /// with zero heap allocations.
        /// </summary>
        public void Evaluate(long songTimeTicks, StoryboardInputLog? log, StoryboardFrameState state)
        {
            ArgumentNullException.ThrowIfNull(state);

            state.EnsureScratchCapacity(numericChannels.Length, colorChannels.Length);
            double[] numericScratch = state.NumericScratch;
            bool[] numericActiveScratch = state.NumericActiveScratch;
            OrtbColorState[] colorScratch = state.ColorScratch;

            state.ResetToDefaults();

            int objLimit = Math.Min(objectSpans.Length, state.Objects.Length);
            for (int i = 0; i < objLimit; i++)
            {
                ref readonly CompiledObjectSpan span = ref objectSpans[i];
                state.Objects[i].Visible = span.IsKnown && songTimeTicks >= span.StartTicks && songTimeTicks <= span.EndTicks;
            }

            // Steps 1-3 for numeric channels: base default, set track, add track (unclamped thousandths).
            for (int i = 0; i < numericChannels.Length; i++)
            {
                CompiledNumericChannel ch = numericChannels[i];
                double val = ch.DefaultValue;
                bool hasValue = ch.HasDefault;

                if (ch.SetKeyframes.Length > 0)
                {
                    int idx = FindLastSetKeyframeIndex(ch.SetKeyframes, songTimeTicks);
                    if (idx >= 0)
                    {
                        val = EvalNumericSetKeyframe(in ch.SetKeyframes[idx], songTimeTicks);
                        hasValue = true;
                    }
                }

                if (ch.AddTrack.HasKeyframes)
                {
                    double addDelta = ch.AddTrack.Evaluate(songTimeTicks);
                    val += addDelta;
                    if (!hasValue && addDelta != 0.0)
                        hasValue = true;
                }

                numericScratch[i] = val;
                numericActiveScratch[i] = hasValue;
            }

            // Steps 1-2 for color channels: "no override" base, then set track.
            for (int i = 0; i < colorChannels.Length; i++)
            {
                CompiledColorChannel ch = colorChannels[i];
                OrtbColorState col = OrtbColorState.None;
                if (ch.SetKeyframes.Length > 0)
                {
                    int idx = FindLastSetKeyframeIndex(ch.SetKeyframes, songTimeTicks);
                    if (idx >= 0)
                        col = EvalColorSetKeyframe(in ch.SetKeyframes[idx], songTimeTicks);
                }
                colorScratch[i] = col;
            }

            // Step 4: reactions from chart-scheduled and live events in chronological order.
            if (log != null && (maxChartReactionDuration >= 0 || maxLiveReactionDuration >= 0))
            {
                ReadOnlySpan<OrtbInputEvent> chartSlice = maxChartReactionDuration >= 0
                    ? log.GetChartEventsInRange(SafeSubtractNonNegative(songTimeTicks, maxChartReactionDuration), songTimeTicks)
                    : ReadOnlySpan<OrtbInputEvent>.Empty;

                if (maxLiveReactionDuration >= 0)
                {
                    lock (log.SyncRoot)
                    {
                        ReadOnlySpan<OrtbInputEvent> liveSlice =
                            log.GetLiveEventsInRange(SafeSubtractNonNegative(songTimeTicks, maxLiveReactionDuration), songTimeTicks);
                        SweepReactions(songTimeTicks, chartSlice, liveSlice, numericScratch, numericActiveScratch, colorScratch);
                    }
                }
                else if (chartSlice.Length > 0)
                {
                    SweepReactions(songTimeTicks, chartSlice, ReadOnlySpan<OrtbInputEvent>.Empty, numericScratch, numericActiveScratch, colorScratch);
                }
            }

            // Step 5: clamp numeric channels to spec range, convert thousandths to float units, and write back.
            WriteBackNumericChannels(state, numericScratch, numericActiveScratch);
            WriteBackColorChannels(state, colorScratch);
        }

        private void SweepReactions(
            long songTimeTicks,
            ReadOnlySpan<OrtbInputEvent> chartSlice,
            ReadOnlySpan<OrtbInputEvent> liveSlice,
            double[] numericScratch,
            bool[] numericActiveScratch,
            OrtbColorState[] colorScratch)
        {
            int ci = 0, li = 0;
            while (ci < chartSlice.Length || li < liveSlice.Length)
            {
                bool takeChart = li >= liveSlice.Length ||
                    (ci < chartSlice.Length && chartSlice[ci].TimeTicks <= liveSlice[li].TimeTicks);
                ref readonly OrtbInputEvent ev = ref (takeChart ? ref chartSlice[ci++] : ref liveSlice[li++]);
                ApplyEventReactions(songTimeTicks, in ev, numericScratch, numericActiveScratch, colorScratch);
            }
        }

        private void ApplyEventReactions(
            long songTimeTicks,
            in OrtbInputEvent ev,
            double[] numericScratch,
            bool[] numericActiveScratch,
            OrtbColorState[] colorScratch)
        {
            int trigIdx = (int)ev.Trigger;
            if ((uint)trigIdx >= TriggerCount)
                return;

            CompiledReaction[] list = reactionsByTrigger[trigIdx];
            if (list.Length == 0 || songTimeTicks < ev.TimeTicks)
                return;

            ulong elapsed = (ulong)songTimeTicks - (ulong)ev.TimeTicks;
            if (elapsed >= (ulong)maxDurationByTrigger[trigIdx])
                return;

            for (int r = 0; r < list.Length; r++)
            {
                CompiledReaction reaction = list[r];
                if (elapsed >= (ulong)reaction.MaxEffectDurationTicks)
                    continue;
                if (reaction.HasFrom && ev.TimeTicks < reaction.FromTicks)
                    continue;
                if (reaction.HasUntil && ev.TimeTicks >= reaction.UntilTicks)
                    continue;
                if (reaction.HasKeyFilter && ((uint)ev.KeyNumber >= FormatKeys.KeyCount || (reaction.KeyMask & (1UL << ev.KeyNumber)) == 0))
                    continue;
                if (reaction.HasNoteTypeFilter && (!ev.NoteType.HasValue || (uint)ev.NoteType.Value > 3 || (reaction.NoteTypeMask & (1 << (int)ev.NoteType.Value)) == 0))
                    continue;
                if (reaction.HasJudgmentFilter && (!ev.JudgmentId.HasValue || ev.JudgmentId.Value > 5 || (reaction.JudgmentMask & (1 << ev.JudgmentId.Value)) == 0))
                    continue;

                CompiledEffect[] effects = reaction.Effects;
                for (int e = 0; e < effects.Length; e++)
                {
                    CompiledEffect eff = effects[e];
                    if (elapsed >= (ulong)eff.TotalDurationTicks)
                        continue;

                    double env = EvaluateEnvelope(elapsed, eff);
                    if (env == 0.0)
                        continue;

                    if (eff.IsEventKey)
                    {
                        if ((uint)ev.KeyNumber < FormatKeys.KeyCount)
                            ApplyEffectToSlot(eff, eff.SlotIds[ev.KeyNumber], env, numericScratch, numericActiveScratch, colorScratch);
                    }
                    else
                    {
                        int[] slots = eff.SlotIds;
                        for (int s = 0; s < slots.Length; s++)
                            ApplyEffectToSlot(eff, slots[s], env, numericScratch, numericActiveScratch, colorScratch);
                    }
                }
            }
        }

        private static void ApplyEffectToSlot(
            CompiledEffect eff,
            int slotId,
            double env,
            double[] numericScratch,
            bool[] numericActiveScratch,
            OrtbColorState[] colorScratch)
        {
            if (eff.IsColor)
            {
                colorScratch[slotId] = colorScratch[slotId].BlendToward((uint)eff.Amount, (float)env);
            }
            else
            {
                double delta = eff.Amount * env;
                numericScratch[slotId] += delta;
                if (!numericActiveScratch[slotId] && delta != 0.0)
                    numericActiveScratch[slotId] = true;
            }
        }

        private static double EvaluateEnvelope(ulong elapsed, CompiledEffect eff)
        {
            ulong attack = (ulong)eff.AttackTicks;
            if (elapsed < attack)
                return StoryboardEasing.Evaluate(eff.Ease, (double)elapsed / eff.AttackTicks);

            ulong holdEnd = attack + (ulong)eff.HoldTicks;
            if (elapsed < holdEnd)
                return 1.0;

            if (eff.ReleaseTicks <= 0)
                return 0.0;

            double releaseProgress = (double)(elapsed - holdEnd) / eff.ReleaseTicks;
            return 1.0 - StoryboardEasing.Evaluate(eff.Ease, releaseProgress);
        }

        private void WriteBackNumericChannels(StoryboardFrameState state, double[] numericScratch, bool[] numericActiveScratch)
        {
            for (int i = 0; i < numericChannels.Length; i++)
            {
                CompiledNumericChannel ch = numericChannels[i];
                if (!numericActiveScratch[i])
                    continue;

                double val = numericScratch[i];
                if (ch.ClampMin && val < ch.MinValue) val = ch.MinValue;
                if (ch.ClampMax && val > ch.MaxValue) val = ch.MaxValue;
                float unitVal = (float)(val / 1000.0);

                switch (ch.TargetKind)
                {
                    case OrtbTargetKind.Playfield:
                        switch (ch.Channel)
                        {
                            case OrtbChannel.X: state.Playfield.X = unitVal; break;
                            case OrtbChannel.Y: state.Playfield.Y = unitVal; break;
                            case OrtbChannel.Rotation: state.Playfield.Rotation = unitVal; break;
                            case OrtbChannel.Scale: state.Playfield.Scale = unitVal; break;
                            case OrtbChannel.ScaleX: state.Playfield.ScaleX = unitVal; break;
                            case OrtbChannel.ScaleY: state.Playfield.ScaleY = unitVal; break;
                            case OrtbChannel.Alpha: state.Playfield.Alpha = unitVal; break;
                            case OrtbChannel.PivotX: state.Playfield.PivotX = unitVal; break;
                            case OrtbChannel.PivotY: state.Playfield.PivotY = unitVal; break;
                        }
                        break;
                    case OrtbTargetKind.Camera:
                        switch (ch.Channel)
                        {
                            case OrtbChannel.X: state.Camera.X = unitVal; break;
                            case OrtbChannel.Y: state.Camera.Y = unitVal; break;
                            case OrtbChannel.Rotation: state.Camera.Rotation = unitVal; break;
                            case OrtbChannel.Zoom: state.Camera.Zoom = unitVal; break;
                        }
                        break;
                    case OrtbTargetKind.Background:
                        switch (ch.Channel)
                        {
                            case OrtbChannel.X: state.Background.X = unitVal; break;
                            case OrtbChannel.Y: state.Background.Y = unitVal; break;
                            case OrtbChannel.Rotation: state.Background.Rotation = unitVal; break;
                            case OrtbChannel.Scale: state.Background.Scale = unitVal; break;
                            case OrtbChannel.Dim: state.Background.Dim = unitVal; break;
                        }
                        break;
                    case OrtbTargetKind.Hud:
                        switch (ch.Channel)
                        {
                            case OrtbChannel.X: state.Hud.X = unitVal; break;
                            case OrtbChannel.Y: state.Hud.Y = unitVal; break;
                            case OrtbChannel.Rotation: state.Hud.Rotation = unitVal; break;
                            case OrtbChannel.Scale: state.Hud.Scale = unitVal; break;
                            case OrtbChannel.ScaleX: state.Hud.ScaleX = unitVal; break;
                            case OrtbChannel.ScaleY: state.Hud.ScaleY = unitVal; break;
                            case OrtbChannel.Alpha: state.Hud.Alpha = unitVal; break;
                        }
                        break;
                    case OrtbTargetKind.Key:
                        WriteKeyNumeric(ref state.Keys[ch.TargetIndex], ch.Channel, unitVal);
                        break;
                    case OrtbTargetKind.Note:
                        WriteNoteNumeric(ref state.Notes[ch.TargetIndex], ch.Channel, unitVal);
                        break;
                    case OrtbTargetKind.Ring:
                        WriteRingNumeric(ref state.Rings[ch.TargetIndex], ch.Channel, unitVal);
                        break;
                    case OrtbTargetKind.Typing:
                        if ((uint)ch.TargetIndex < (uint)state.TypingSections.Length)
                            WriteTypingNumeric(ref state.TypingSections[ch.TargetIndex], ch.Channel, unitVal);
                        break;
                    case OrtbTargetKind.Object:
                        if ((uint)ch.TargetIndex < (uint)state.Objects.Length)
                            WriteObjectNumeric(ref state.Objects[ch.TargetIndex], ch.Channel, unitVal);
                        break;
                }
            }
        }

        private static void WriteKeyNumeric(ref OrtbKeyState dst, OrtbChannel channel, float val)
        {
            switch (channel)
            {
                case OrtbChannel.X: dst.X = val; break;
                case OrtbChannel.Y: dst.Y = val; break;
                case OrtbChannel.Rotation: dst.Rotation = val; break;
                case OrtbChannel.Scale: dst.Scale = val; break;
                case OrtbChannel.Alpha: dst.Alpha = val; break;
            }
        }

        private static void WriteNoteNumeric(ref OrtbNoteState dst, OrtbChannel channel, float val)
        {
            switch (channel)
            {
                case OrtbChannel.X: dst.X = val; break;
                case OrtbChannel.Y: dst.Y = val; break;
                case OrtbChannel.Rotation: dst.Rotation = val; break;
                case OrtbChannel.Scale: dst.Scale = val; break;
                case OrtbChannel.Alpha: dst.Alpha = val; break;
            }
        }

        private static void WriteRingNumeric(ref OrtbRingState dst, OrtbChannel channel, float val)
        {
            switch (channel)
            {
                case OrtbChannel.Scale: dst.Scale = val; break;
                case OrtbChannel.Alpha: dst.Alpha = val; break;
                case OrtbChannel.Thickness:
                    dst.HasThicknessOverride = true;
                    dst.ThicknessPx = val;
                    break;
            }
        }

        private static void WriteTypingNumeric(ref OrtbTypingState dst, OrtbChannel channel, float val)
        {
            switch (channel)
            {
                case OrtbChannel.X: dst.X = val; break;
                case OrtbChannel.Y: dst.Y = val; break;
                case OrtbChannel.Rotation: dst.Rotation = val; break;
                case OrtbChannel.Scale: dst.Scale = val; break;
                case OrtbChannel.Alpha: dst.Alpha = val; break;
            }
        }

        private static void WriteObjectNumeric(ref OrtbObjectState dst, OrtbChannel channel, float val)
        {
            switch (channel)
            {
                case OrtbChannel.X: dst.X = val; break;
                case OrtbChannel.Y: dst.Y = val; break;
                case OrtbChannel.Rotation: dst.Rotation = val; break;
                case OrtbChannel.Scale: dst.Scale = val; break;
                case OrtbChannel.ScaleX: dst.ScaleX = val; break;
                case OrtbChannel.ScaleY: dst.ScaleY = val; break;
                case OrtbChannel.Alpha: dst.Alpha = val; break;
            }
        }

        private void WriteBackColorChannels(StoryboardFrameState state, OrtbColorState[] colorScratch)
        {
            for (int i = 0; i < colorChannels.Length; i++)
            {
                CompiledColorChannel ch = colorChannels[i];
                OrtbColorState col = colorScratch[i];
                switch (ch.TargetKind)
                {
                    case OrtbTargetKind.Background:
                        if (ch.Channel == OrtbChannel.Color) state.Background.Color = col;
                        break;
                    case OrtbTargetKind.Key:
                        switch (ch.Channel)
                        {
                            case OrtbChannel.Fill: state.Keys[ch.TargetIndex].Fill = col; break;
                            case OrtbChannel.Border: state.Keys[ch.TargetIndex].Border = col; break;
                            case OrtbChannel.Label: state.Keys[ch.TargetIndex].Label = col; break;
                            case OrtbChannel.Glow: state.Keys[ch.TargetIndex].Glow = col; break;
                        }
                        break;
                    case OrtbTargetKind.Note:
                        if (ch.Channel == OrtbChannel.Fill) state.Notes[ch.TargetIndex].Fill = col;
                        break;
                    case OrtbTargetKind.Ring:
                        if (ch.Channel == OrtbChannel.Color) state.Rings[ch.TargetIndex].Color = col;
                        else if (ch.Channel == OrtbChannel.ColorEnd) state.Rings[ch.TargetIndex].ColorEnd = col;
                        break;
                    case OrtbTargetKind.Typing:
                        if ((uint)ch.TargetIndex < (uint)state.TypingSections.Length)
                        {
                            switch (ch.Channel)
                            {
                                case OrtbChannel.ColorTyped: state.TypingSections[ch.TargetIndex].ColorTyped = col; break;
                                case OrtbChannel.ColorPending: state.TypingSections[ch.TargetIndex].ColorPending = col; break;
                                case OrtbChannel.ColorCurrent: state.TypingSections[ch.TargetIndex].ColorCurrent = col; break;
                            }
                        }
                        break;
                    case OrtbTargetKind.Object:
                        if ((uint)ch.TargetIndex < (uint)state.Objects.Length && ch.Channel == OrtbChannel.Color)
                            state.Objects[ch.TargetIndex].Color = col;
                        break;
                }
            }
        }

        private static int ResolveTypingSectionCount(OrtbStoryboard storyboard, int? explicitCount)
        {
            if (explicitCount.HasValue)
                return Math.Max(0, explicitCount.Value);

            int maxIndex = -1;
            if (storyboard.Tracks != null)
            {
                for (int i = 0; i < storyboard.Tracks.Count; i++)
                {
                    OrtbTargetRef target = storyboard.Tracks[i].Target;
                    if (target.Kind == OrtbTargetKind.Typing && target.Index is int idx && idx >= 0 && idx > maxIndex)
                        maxIndex = idx;
                }
            }
            if (storyboard.Reactions != null)
            {
                for (int i = 0; i < storyboard.Reactions.Count; i++)
                {
                    List<OrtbEffect>? effects = storyboard.Reactions[i].Effects;
                    if (effects == null) continue;
                    for (int j = 0; j < effects.Count; j++)
                    {
                        OrtbTargetRef target = effects[j].Target;
                        if (target.Kind == OrtbTargetKind.Typing && target.Index is int idx && idx >= 0 && idx > maxIndex)
                            maxIndex = idx;
                    }
                }
            }
            if (storyboard.TypingStyles != null)
            {
                for (int i = 0; i < storyboard.TypingStyles.Count; i++)
                {
                    if (storyboard.TypingStyles[i].Section is int idx && idx >= 0 && idx > maxIndex)
                        maxIndex = idx;
                }
            }

            return maxIndex < 0 ? 0 : Math.Min(maxIndex + 1, OrtbLimits.DefaultMaxTypingStyles);
        }

        private void CollectTracks(
            OrtbStoryboard storyboard,
            Dictionary<ChannelKey, List<RawKeyframe>> numericSetRaw,
            Dictionary<ChannelKey, List<RawKeyframe>> numericAddRaw,
            Dictionary<ChannelKey, List<RawKeyframe>> colorSetRaw,
            Dictionary<ChannelKey, int> numericSlotMap,
            List<ChannelKey> numericKeys,
            Dictionary<ChannelKey, int> colorSlotMap,
            List<ChannelKey> colorKeys)
        {
            if (storyboard.Tracks == null || storyboard.Tracks.Count == 0)
                return;

            var expandedIndices = new List<int>(FormatKeys.KeyCount);
            for (int t = 0; t < storyboard.Tracks.Count; t++)
            {
                OrtbTrack track = storyboard.Tracks[t];
                if (track.Keyframes == null || track.Keyframes.Count == 0)
                    continue;
                if (!OrtbChannelInfo.TryGet((ulong)track.Channel, out OrtbChannelInfo? info))
                    continue;
                if (!info.AcceptsTarget(track.Target.Kind))
                    continue;
                if (info.IsColor && track.Mode == OrtbTrackMode.Add)
                    continue;

                expandedIndices.Clear();
                ExpandTargetIndices(track.Target, allowEventKey: false, expandedIndices);
                if (expandedIndices.Count == 0)
                    continue;

                var targetDict = info.IsColor
                    ? colorSetRaw
                    : (track.Mode == OrtbTrackMode.Set ? numericSetRaw : numericAddRaw);

                for (int e = 0; e < expandedIndices.Count; e++)
                {
                    var key = new ChannelKey(track.Target.Kind, expandedIndices[e], track.Channel);
                    if (info.IsColor)
                        GetOrCreateSlot(colorSlotMap, colorKeys, key);
                    else
                        GetOrCreateSlot(numericSlotMap, numericKeys, key);

                    if (!targetDict.TryGetValue(key, out List<RawKeyframe>? list))
                    {
                        list = new List<RawKeyframe>(track.Keyframes.Count);
                        targetDict[key] = list;
                    }

                    for (int k = 0; k < track.Keyframes.Count; k++)
                    {
                        OrtbKeyframe kf = track.Keyframes[k];
                        list.Add(new RawKeyframe(kf.StartTicks, kf.DurationTicks, kf.Value, kf.Ease, t, k));
                    }
                }
            }
        }

        private void ExpandTargetIndices(OrtbTargetRef target, bool allowEventKey, List<int> output)
        {
            switch (target.Kind)
            {
                case OrtbTargetKind.Playfield:
                case OrtbTargetKind.Camera:
                case OrtbTargetKind.Background:
                case OrtbTargetKind.Hud:
                    if (!target.Index.HasValue)
                        output.Add(0);
                    break;
                case OrtbTargetKind.Key:
                case OrtbTargetKind.Note:
                case OrtbTargetKind.Ring:
                    if (!target.Index.HasValue)
                    {
                        for (int k = 0; k < FormatKeys.KeyCount; k++)
                            output.Add(k);
                    }
                    else if (target.Index.Value == -1 && allowEventKey)
                    {
                        output.Add(-1);
                    }
                    else if ((uint)target.Index.Value < FormatKeys.KeyCount)
                    {
                        output.Add(target.Index.Value);
                    }
                    break;
                case OrtbTargetKind.Typing:
                    if (!target.Index.HasValue)
                    {
                        for (int s = 0; s < TypingSectionCount; s++)
                            output.Add(s);
                    }
                    else if ((uint)target.Index.Value < (uint)TypingSectionCount)
                    {
                        output.Add(target.Index.Value);
                    }
                    break;
                case OrtbTargetKind.Object:
                    if (target.Index is int oi && (uint)oi < (uint)objectSpans.Length && objectSpans[oi].IsKnown)
                        output.Add(oi);
                    break;
            }
        }

        private static int GetOrCreateSlot(Dictionary<ChannelKey, int> map, List<ChannelKey> keys, ChannelKey key)
        {
            if (map.TryGetValue(key, out int id))
                return id;
            id = keys.Count;
            map[key] = id;
            keys.Add(key);
            return id;
        }

        private CompiledReaction[][] CompileReactions(
            OrtbStoryboard storyboard,
            Dictionary<ChannelKey, int> numericSlotMap,
            List<ChannelKey> numericKeys,
            Dictionary<ChannelKey, int> colorSlotMap,
            List<ChannelKey> colorKeys,
            out long[] maxByTrigger,
            out long maxChartDuration,
            out long maxLiveDuration)
        {
            maxByTrigger = new long[TriggerCount];
            var buckets = new List<CompiledReaction>?[TriggerCount];
            var expandedIndices = new List<int>(FormatKeys.KeyCount);

            if (storyboard.Reactions != null)
            {
                for (int r = 0; r < storyboard.Reactions.Count; r++)
                {
                    OrtbReaction src = storyboard.Reactions[r];
                    int trigIdx = (int)src.Trigger;
                    if ((uint)trigIdx >= TriggerCount || src.Effects == null || src.Effects.Count == 0)
                        continue;

                    CompiledEffect[] compiledEffects = CompileEffects(
                        src.Effects,
                        expandedIndices,
                        numericSlotMap,
                        numericKeys,
                        colorSlotMap,
                        colorKeys,
                        out long reactionMaxDuration);

                    if (compiledEffects.Length == 0)
                        continue;

                    BuildReactionFilterMasks(
                        src,
                        out bool hasKeyFilter, out ulong keyMask,
                        out bool hasTypeFilter, out byte typeMask,
                        out bool hasJudgFilter, out byte judgMask);

                    var compiled = new CompiledReaction(
                        src.Trigger,
                        hasKeyFilter, keyMask,
                        hasTypeFilter, typeMask,
                        hasJudgFilter, judgMask,
                        src.FromTicks.HasValue, src.FromTicks ?? 0L,
                        src.UntilTicks.HasValue, src.UntilTicks ?? 0L,
                        reactionMaxDuration,
                        compiledEffects);

                    (buckets[trigIdx] ??= new List<CompiledReaction>()).Add(compiled);
                    if (reactionMaxDuration > maxByTrigger[trigIdx])
                        maxByTrigger[trigIdx] = reactionMaxDuration;
                }
            }

            var result = new CompiledReaction[TriggerCount][];
            maxChartDuration = -1;
            maxLiveDuration = -1;
            for (int t = 0; t < TriggerCount; t++)
            {
                result[t] = buckets[t] != null ? buckets[t]!.ToArray() : Array.Empty<CompiledReaction>();
                if (result[t].Length == 0) continue;
                if (StoryboardInputLog.IsChartTrigger((OrtbTrigger)t))
                {
                    if (maxByTrigger[t] > maxChartDuration) maxChartDuration = maxByTrigger[t];
                }
                else
                {
                    if (maxByTrigger[t] > maxLiveDuration) maxLiveDuration = maxByTrigger[t];
                }
            }
            return result;
        }

        private CompiledEffect[] CompileEffects(
            List<OrtbEffect> effects,
            List<int> expandedIndices,
            Dictionary<ChannelKey, int> numericSlotMap,
            List<ChannelKey> numericKeys,
            Dictionary<ChannelKey, int> colorSlotMap,
            List<ChannelKey> colorKeys,
            out long maxDuration)
        {
            maxDuration = 0;
            var compiled = new List<CompiledEffect>(effects.Count);
            for (int i = 0; i < effects.Count; i++)
            {
                OrtbEffect eff = effects[i];
                if (!OrtbChannelInfo.TryGet((ulong)eff.Channel, out OrtbChannelInfo? info))
                    continue;
                if (!info.AcceptsTarget(eff.Target.Kind))
                    continue;

                expandedIndices.Clear();
                ExpandTargetIndices(eff.Target, allowEventKey: true, expandedIndices);
                if (expandedIndices.Count == 0)
                    continue;

                bool isEventKey = expandedIndices.Count == 1 && expandedIndices[0] == -1;
                int[] slotIds;
                if (isEventKey)
                {
                    slotIds = new int[FormatKeys.KeyCount];
                    for (int k = 0; k < FormatKeys.KeyCount; k++)
                    {
                        var key = new ChannelKey(eff.Target.Kind, k, eff.Channel);
                        slotIds[k] = info.IsColor
                            ? GetOrCreateSlot(colorSlotMap, colorKeys, key)
                            : GetOrCreateSlot(numericSlotMap, numericKeys, key);
                    }
                }
                else
                {
                    slotIds = new int[expandedIndices.Count];
                    for (int j = 0; j < expandedIndices.Count; j++)
                    {
                        var key = new ChannelKey(eff.Target.Kind, expandedIndices[j], eff.Channel);
                        slotIds[j] = info.IsColor
                            ? GetOrCreateSlot(colorSlotMap, colorKeys, key)
                            : GetOrCreateSlot(numericSlotMap, numericKeys, key);
                    }
                }

                long atk = Math.Max(0L, eff.AttackTicks);
                long hold = Math.Max(0L, eff.HoldTicks);
                long rel = Math.Max(0L, eff.ReleaseTicks);
                var item = new CompiledEffect(info.IsColor, isEventKey, eff.Amount, atk, hold, rel, eff.Ease, slotIds);
                if (item.TotalDurationTicks > maxDuration)
                    maxDuration = item.TotalDurationTicks;
                compiled.Add(item);
            }
            return compiled.Count == 0 ? Array.Empty<CompiledEffect>() : compiled.ToArray();
        }

        private static void BuildReactionFilterMasks(
            OrtbReaction src,
            out bool hasKeyFilter,
            out ulong keyMask,
            out bool hasTypeFilter,
            out byte typeMask,
            out bool hasJudgFilter,
            out byte judgMask)
        {
            hasKeyFilter = src.Keys != null;
            keyMask = 0UL;
            if (src.Keys != null)
            {
                for (int i = 0; i < src.Keys.Count; i++)
                {
                    byte k = src.Keys[i];
                    if (k < FormatKeys.KeyCount)
                        keyMask |= 1UL << k;
                }
            }

            hasTypeFilter = src.NoteTypes != null;
            typeMask = 0;
            if (src.NoteTypes != null)
            {
                for (int i = 0; i < src.NoteTypes.Count; i++)
                {
                    byte nt = (byte)src.NoteTypes[i];
                    if (nt <= 3)
                        typeMask |= (byte)(1 << nt);
                }
            }

            hasJudgFilter = src.Judgments != null;
            judgMask = 0;
            if (src.Judgments != null)
            {
                for (int i = 0; i < src.Judgments.Count; i++)
                {
                    byte j = src.Judgments[i];
                    if (j <= 5)
                        judgMask |= (byte)(1 << j);
                }
            }
        }

        private static CompiledNumericChannel[] CompileNumericChannels(
            List<ChannelKey> keys,
            Dictionary<ChannelKey, List<RawKeyframe>> setRaw,
            Dictionary<ChannelKey, List<RawKeyframe>> addRaw)
        {
            if (keys.Count == 0)
                return Array.Empty<CompiledNumericChannel>();

            var result = new CompiledNumericChannel[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                ChannelKey key = keys[i];
                OrtbChannelInfo info = OrtbChannelInfo.Get(key.Channel);
                double defaultValue = info.DefaultValue ?? 0L;

                CompiledNumericSetKeyframe[] setKfs = setRaw.TryGetValue(key, out List<RawKeyframe>? sList)
                    ? CompileNumericSetKeyframes(sList, defaultValue)
                    : Array.Empty<CompiledNumericSetKeyframe>();

                CompiledAddTrack addTrack = addRaw.TryGetValue(key, out List<RawKeyframe>? aList)
                    ? CompileAddTrack(aList)
                    : CompiledAddTrack.Empty;

                result[i] = new CompiledNumericChannel(key, info, setKfs, addTrack);
            }
            return result;
        }

        private static CompiledColorChannel[] CompileColorChannels(
            List<ChannelKey> keys,
            Dictionary<ChannelKey, List<RawKeyframe>> setRaw)
        {
            if (keys.Count == 0)
                return Array.Empty<CompiledColorChannel>();

            var result = new CompiledColorChannel[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                ChannelKey key = keys[i];
                CompiledColorSetKeyframe[] setKfs = setRaw.TryGetValue(key, out List<RawKeyframe>? sList)
                    ? CompileColorSetKeyframes(sList)
                    : Array.Empty<CompiledColorSetKeyframe>();

                result[i] = new CompiledColorChannel(key, setKfs);
            }
            return result;
        }

        private static int CompareRawKeyframes(RawKeyframe a, RawKeyframe b)
        {
            int cmp = a.StartTicks.CompareTo(b.StartTicks);
            if (cmp != 0) return cmp;
            cmp = a.TrackOrder.CompareTo(b.TrackOrder);
            return cmp != 0 ? cmp : a.KeyframeOrder.CompareTo(b.KeyframeOrder);
        }

        private static CompiledNumericSetKeyframe[] CompileNumericSetKeyframes(List<RawKeyframe> raw, double defaultValue)
        {
            raw.Sort(CompareRawKeyframes);
            var compiled = new CompiledNumericSetKeyframe[raw.Count];
            for (int i = 0; i < raw.Count; i++)
            {
                RawKeyframe kf = raw[i];
                double startVal = i == 0
                    ? defaultValue
                    : EvalNumericSetKeyframe(in compiled[i - 1], kf.StartTicks);
                double endVal = kf.Value ?? 0L;
                compiled[i] = new CompiledNumericSetKeyframe(kf.StartTicks, Math.Max(0L, kf.DurationTicks), startVal, endVal, kf.Ease);
            }
            return compiled;
        }

        private static CompiledColorSetKeyframe[] CompileColorSetKeyframes(List<RawKeyframe> raw)
        {
            raw.Sort(CompareRawKeyframes);
            var compiled = new CompiledColorSetKeyframe[raw.Count];
            for (int i = 0; i < raw.Count; i++)
            {
                RawKeyframe kf = raw[i];
                OrtbColorState startColor = i == 0
                    ? OrtbColorState.None
                    : EvalColorSetKeyframe(in compiled[i - 1], kf.StartTicks);
                OrtbColorState endColor = kf.Value.HasValue
                    ? OrtbColorState.FromRgba((uint)kf.Value.Value)
                    : OrtbColorState.None;
                long dur = kf.Value.HasValue ? Math.Max(0L, kf.DurationTicks) : 0L;
                compiled[i] = new CompiledColorSetKeyframe(kf.StartTicks, dur, startColor, endColor, kf.Ease);
            }
            return compiled;
        }

        private static CompiledAddTrack CompileAddTrack(List<RawKeyframe> raw)
        {
            if (raw.Count == 0)
                return CompiledAddTrack.Empty;

            var byEnd = new (long EndTicks, double Amount)[raw.Count];
            var activeList = new List<CompiledAddActiveKeyframe>();

            for (int i = 0; i < raw.Count; i++)
            {
                RawKeyframe kf = raw[i];
                long dur = Math.Max(0L, kf.DurationTicks);
                long end = SafeAdd(kf.StartTicks, dur);
                double amt = kf.Value ?? 0L;
                byEnd[i] = (end, amt);
                if (dur > 0)
                    activeList.Add(new CompiledAddActiveKeyframe(kf.StartTicks, end, dur, amt, kf.Ease));
            }

            Array.Sort(byEnd, static (a, b) => a.EndTicks.CompareTo(b.EndTicks));
            var endTicksSorted = new long[byEnd.Length];
            var prefixSums = new double[byEnd.Length + 1];
            double acc = 0.0;
            for (int i = 0; i < byEnd.Length; i++)
            {
                endTicksSorted[i] = byEnd[i].EndTicks;
                acc += byEnd[i].Amount;
                prefixSums[i + 1] = acc;
            }

            CompiledAddActiveKeyframe[] activeCandidates;
            long[] treeMaxEnd;
            if (activeList.Count == 0)
            {
                activeCandidates = Array.Empty<CompiledAddActiveKeyframe>();
                treeMaxEnd = Array.Empty<long>();
            }
            else
            {
                activeList.Sort(static (a, b) => a.StartTicks.CompareTo(b.StartTicks));
                activeCandidates = activeList.ToArray();
                treeMaxEnd = new long[activeCandidates.Length];
                BuildTreeMaxEnd(activeCandidates, treeMaxEnd, 0, activeCandidates.Length - 1);
            }

            return new CompiledAddTrack(endTicksSorted, prefixSums, activeCandidates, treeMaxEnd);
        }

        private static long BuildTreeMaxEnd(CompiledAddActiveKeyframe[] items, long[] treeMaxEnd, int lo, int hi)
        {
            if (lo > hi)
                return long.MinValue;
            int mid = lo + ((hi - lo) >> 1);
            long left = BuildTreeMaxEnd(items, treeMaxEnd, lo, mid - 1);
            long right = BuildTreeMaxEnd(items, treeMaxEnd, mid + 1, hi);
            long max = items[mid].EndTicks;
            if (left > max) max = left;
            if (right > max) max = right;
            treeMaxEnd[mid] = max;
            return max;
        }

        private static double EvalNumericSetKeyframe(in CompiledNumericSetKeyframe kf, long songTimeTicks)
        {
            if (kf.DurationTicks <= 0)
                return kf.EndValue;
            double p = StoryboardEasing.ComputeProgress(songTimeTicks, kf.StartTicks, kf.DurationTicks);
            if (p <= 0.0)
                return kf.StartValue;
            if (p >= 1.0)
                return kf.EndValue;
            double e = StoryboardEasing.Evaluate(kf.Ease, p);
            return kf.StartValue + (kf.EndValue - kf.StartValue) * e;
        }

        private static OrtbColorState EvalColorSetKeyframe(in CompiledColorSetKeyframe kf, long songTimeTicks)
        {
            if (kf.DurationTicks <= 0)
                return kf.EndColor;
            double p = StoryboardEasing.ComputeProgress(songTimeTicks, kf.StartTicks, kf.DurationTicks);
            if (p <= 0.0)
                return kf.StartColor;
            if (p >= 1.0)
                return kf.EndColor;
            double e = StoryboardEasing.Evaluate(kf.Ease, p);
            if (e == 0.0)
                return kf.StartColor;
            if (e == 1.0)
                return kf.EndColor;
            return OrtbColorState.Lerp(in kf.StartColor, in kf.EndColor, (float)e);
        }

        private static int FindLastSetKeyframeIndex(CompiledNumericSetKeyframe[] keyframes, long songTimeTicks)
        {
            int lo = 0, hi = keyframes.Length;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (keyframes[mid].StartTicks <= songTimeTicks) lo = mid + 1;
                else hi = mid;
            }
            return lo - 1;
        }

        private static int FindLastSetKeyframeIndex(CompiledColorSetKeyframe[] keyframes, long songTimeTicks)
        {
            int lo = 0, hi = keyframes.Length;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (keyframes[mid].StartTicks <= songTimeTicks) lo = mid + 1;
                else hi = mid;
            }
            return lo - 1;
        }

        private static int UpperBound(long[] sorted, long target)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (sorted[mid] <= target) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        private static long SafeAdd(long a, long b)
        {
            if (b > 0 && a > long.MaxValue - b) return long.MaxValue;
            if (b < 0 && a < long.MinValue - b) return long.MinValue;
            return a + b;
        }

        private static long SafeSubtractNonNegative(long t, long nonNegativeDuration) =>
            nonNegativeDuration > 0 && t < long.MinValue + nonNegativeDuration
                ? long.MinValue
                : t - nonNegativeDuration;
    }
}
