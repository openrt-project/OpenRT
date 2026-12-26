using System;
using System.Collections.Generic;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay.Drawables
{
    /// <summary>
    /// What drawing needs of one lane note: its index in the chart, and its start and end in ticks and in the scroll
    /// curve's visual seconds. A note that is not a hold ends where it starts, and no end is before its start.
    /// </summary>
    public readonly record struct VsrgPreparedNote(
        int Index,
        NoteType Type,
        byte Column,
        long StartTicks,
        long EndTicks,
        double StartVisualSeconds,
        double EndVisualSeconds);

    /// <summary>A hold's visual state forced by a preview scene, in place of the judge session's.</summary>
    public readonly record struct VsrgHoldOverride(VsrgHoldVisualState State, long? ConsumedTicks);

    /// <summary>Where one visible note goes: <see cref="NoteY"/> for a tap or mine, <see cref="Hold"/> for a long note.</summary>
    public readonly record struct VsrgNotePlacement(float NoteY, VsrgHoldBodyGeometry Hold);

    /// <summary>
    /// A chart's lane notes prepared once, so that a frame places every note by arithmetic, without a search, and a tick
    /// checks only the holds that have started. Holds no state of a play; GPU-free.
    /// </summary>
    public sealed class VsrgPreparedNotes
    {
        private readonly VsrgScrollCurve curve;
        private readonly VsrgPreparedNote[] notes;
        private readonly VsrgPreparedNote[] holdsByStart;

        private VsrgPreparedNotes(VsrgScrollCurve curve, VsrgPreparedNote[] notes, VsrgPreparedNote[] holdsByStart)
        {
            this.curve = curve;
            this.notes = notes;
            this.holdsByStart = holdsByStart;
        }

        /// <summary>The notes in chart order, which is the order they are drawn in. Typing notes are left out.</summary>
        public ReadOnlySpan<VsrgPreparedNote> Notes => notes;

        /// <summary>Prepares <paramref name="source"/> for scrolling along <paramref name="curve"/>.</summary>
        public static VsrgPreparedNotes From(IReadOnlyList<HitNote> source, VsrgScrollCurve curve)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(curve);

            var lane = new List<VsrgPreparedNote>(source.Count);
            var holds = new List<VsrgPreparedNote>();
            for (int i = 0; i < source.Count; i++)
            {
                HitNote note = source[i];
                NoteType type = note.Type;
                if (type == NoteType.Typing)
                    continue;

                long start = note.StartTime.Ticks;
                long end = type == NoteType.Hold ? Math.Max(start, note.EffectiveEndTime.Ticks) : start;
                var prepared = new VsrgPreparedNote(
                    i, type, note.Column, start, end, curve.GetVisualTimeSeconds(start), curve.GetVisualTimeSeconds(end));
                lane.Add(prepared);
                if (type == NoteType.Hold)
                    holds.Add(prepared);
            }

            holds.Sort(static (a, b) =>
            {
                int cmp = a.StartTicks.CompareTo(b.StartTicks);
                return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
            });

            return new VsrgPreparedNotes(curve, lane.ToArray(), holds.ToArray());
        }

        /// <summary>The long notes among <see cref="Notes"/>, in the order they start.</summary>
        public ReadOnlySpan<VsrgPreparedNote> HoldsByStart => holdsByStart;

        /// <summary>The curve's visual time at <paramref name="chartTicks"/>, which a frame reads once for all its notes.</summary>
        public double VisualSecondsAt(long chartTicks) => curve.GetVisualTimeSeconds(chartTicks);

        /// <summary>
        /// Raises each held hold's consumed length to <paramref name="renderTicks"/>, up to its end.
        /// <paramref name="consumedTicks"/> is indexed by chart note index and starts at each note's start, so a hold that
        /// starts after <paramref name="renderTicks"/> has nothing to raise, and neither has any hold after it.
        /// </summary>
        public void AdvanceConsumed(IVsrgJudgeSession session, long renderTicks, long[] consumedTicks)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(consumedTicks);

            foreach (ref readonly VsrgPreparedNote hold in holdsByStart.AsSpan())
            {
                if (hold.StartTicks > renderTicks)
                    break;

                var state = session.GetHoldState(hold.Index);
                if (state is not (VsrgHoldVisualState.Active or VsrgHoldVisualState.DroppedRelit))
                    continue;

                long clamped = Math.Clamp(renderTicks, hold.StartTicks, hold.EndTicks);
                if (clamped > consumedTicks[hold.Index])
                    Volatile.Write(ref consumedTicks[hold.Index], clamped);
            }
        }

        /// <summary>
        /// Places <paramref name="note"/> for one frame. Returns false when nothing of it is drawn: its column is not in the
        /// layout, it is off screen, hidden, judged, or a completed hold. A note off screen is rejected by its position
        /// alone where no state could bring it on screen.
        /// </summary>
        /// <param name="note">A note of <see cref="Notes"/>.</param>
        /// <param name="layout">The playfield's layout this frame.</param>
        /// <param name="currentVisualSeconds"><see cref="VisualSecondsAt"/> of the frame's chart time.</param>
        /// <param name="currentTicks">The frame's chart time.</param>
        /// <param name="rate">The playback rate.</param>
        /// <param name="session">The judge session, or null to show every note as not yet judged.</param>
        /// <param name="consumedTicks">Consumed lengths by chart note index, as <see cref="AdvanceConsumed"/> keeps them.</param>
        /// <param name="holdOverrides">Forced hold states by chart note index, or null.</param>
        /// <param name="hidden">Chart note indices not to draw, or null.</param>
        /// <param name="lightTakenAgain">Whether a long note held again is placed as one held from the start.</param>
        /// <param name="placement">Where the note goes, when the result is true.</param>
        public bool TryPlace(
            in VsrgPreparedNote note,
            VsrgPlayfieldLayout layout,
            double currentVisualSeconds,
            long currentTicks,
            double rate,
            IVsrgJudgeSession? session,
            long[] consumedTicks,
            Dictionary<int, VsrgHoldOverride>? holdOverrides,
            HashSet<int>? hidden,
            bool lightTakenAgain,
            out VsrgNotePlacement placement)
        {
            placement = default;
            if (note.Column >= layout.KeyCount)
                return false;

            float halfNoteH = layout.NoteExtent * 0.5f;
            float cullMargin = MathF.Max(layout.NoteHeight * 3f, layout.NoteExtent);
            float vpH = layout.ViewportHeight;
            float headY = layout.ProjectNoteY(note.StartVisualSeconds, currentVisualSeconds, rate);

            if (note.Type != NoteType.Hold)
            {
                if (headY + halfNoteH < -cullMargin || headY - halfNoteH > vpH + cullMargin)
                    return false;
                if (hidden != null && hidden.Contains(note.Index))
                    return false;
                if (session?.IsNoteJudged(note.Index) ?? false)
                    return false;

                placement = new VsrgNotePlacement(headY, default);
                return true;
            }

            float tailY = layout.ProjectNoteY(note.EndVisualSeconds, currentVisualSeconds, rate);
            bool wholeAbove = MathF.Max(headY, tailY) + halfNoteH < -cullMargin;
            bool wholeBelow = MathF.Min(headY, tailY) - halfNoteH > vpH + cullMargin;

            // Past the receptor's side of the screen, a held body has its tail past the receptor and draws nothing, and any
            // other state draws between head and tail: no state shows it.
            if (layout.Upscroll ? wholeAbove : wholeBelow)
                return false;
            if (hidden != null && hidden.Contains(note.Index))
                return false;

            VsrgHoldOverride forced = default;
            bool isForced = holdOverrides != null && holdOverrides.TryGetValue(note.Index, out forced);
            VsrgHoldVisualState state = isForced
                ? forced.State
                : (session?.GetHoldState(note.Index) ?? VsrgHoldVisualState.Pending);
            if (lightTakenAgain && state == VsrgHoldVisualState.DroppedRelit)
                state = VsrgHoldVisualState.Active;
            if (state == VsrgHoldVisualState.Completed)
                return false;

            // On the side notes come from, only a held body reaches the screen: it is drawn from the receptor to its tail.
            if ((layout.Upscroll ? wholeBelow : wholeAbove)
                && state is not (VsrgHoldVisualState.Active or VsrgHoldVisualState.DroppedRelit))
                return false;

            float? brokenHeadY = null;
            if (state == VsrgHoldVisualState.Dropped)
            {
                long consumed = isForced && forced.ConsumedTicks is long forcedTicks
                    ? forcedTicks
                    : ((uint)note.Index < (uint)consumedTicks.Length
                        ? Volatile.Read(ref consumedTicks[note.Index])
                        : note.StartTicks);
                if (consumed > note.StartTicks)
                    brokenHeadY = layout.ComputeNoteY(curve, consumed, currentTicks, rate);
            }

            VsrgHoldBodyGeometry geom = layout.ComputeHoldGeometry(headY, tailY, state, brokenHeadY);
            if (!geom.DrawBody && !geom.DrawHead && !geom.DrawTail)
                return false;

            float minY = MathF.Min(geom.BodyTopY, MathF.Min(geom.HeadY, geom.TailY)) - halfNoteH;
            float maxY = MathF.Max(geom.BodyBottomY, MathF.Max(geom.HeadY, geom.TailY)) + halfNoteH;
            if (maxY < -cullMargin || minY > vpH + cullMargin)
                return false;

            placement = new VsrgNotePlacement(headY, geom);
            return true;
        }
    }
}
