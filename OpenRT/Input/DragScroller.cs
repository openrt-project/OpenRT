using System;
using System.Collections.Generic;
using System.Numerics;

namespace OpenRT.Input
{
    /// <summary>Where a <see cref="DragScroller"/> is between a press and the list coming to rest.</summary>
    public enum DragPhase
    {
        /// <summary>No press, no glide.</summary>
        Idle,

        /// <summary>The button is down and has not moved far enough to scroll; releasing now is a click.</summary>
        Pressed,

        /// <summary>The button is down and the list follows the pointer.</summary>
        Dragging,

        /// <summary>The button is up and the list keeps moving at the speed of the drag, slowing down.</summary>
        Gliding
    }

    /// <summary>What a release meant.</summary>
    public enum DragOutcome
    {
        /// <summary>No press was held.</summary>
        None,

        /// <summary>The press never became a drag: the control under the press is clicked.</summary>
        Click,

        /// <summary>A drag ended; the list may be gliding on.</summary>
        Dragged,

        /// <summary>The press only stopped a glide, and clicks nothing.</summary>
        Stopped
    }

    /// <summary>
    /// Drag-to-scroll with glide for a list that scrolls along the vertical axis. A press that moves farther than
    /// <see cref="StartDistance"/> from where it went down becomes a drag instead of a click; the list then follows the
    /// pointer, and on release it keeps moving with the speed of the last <see cref="VelocityWindowMs"/> of the drag and
    /// slows down exponentially. A press on a gliding list stops it and clicks nothing.
    /// <para>
    /// The model holds no list and no clock. The caller feeds it points in one unit (the unit it scrolls in) with the
    /// times of the events, applies the distances it returns, and calls <see cref="Advance"/> with the time since the last
    /// frame while it is <see cref="DragPhase.Gliding"/>. Not thread-safe: the owner locks.
    /// </para>
    /// </summary>
    public sealed class DragScroller
    {
        /// <summary>How far a press must move along the axis before it is a drag; a press that moves less is still a click.</summary>
        public const float StartDistance = 10f;

        /// <summary>The span before the release over which the speed is measured.</summary>
        public const double VelocityWindowMs = 100.0;

        /// <summary>The glide's speed falls to 1/e of itself every this many milliseconds.</summary>
        public const double GlideTimeConstantMs = 325.0;

        /// <summary>A drag released slower than this (units per millisecond) does not glide.</summary>
        public const float MinimumGlideSpeed = 0.15f;

        /// <summary>A glide slower than this (units per millisecond) has come to rest.</summary>
        public const float RestSpeed = 0.02f;

        /// <summary>The fastest glide (units per millisecond), so one wild flick cannot throw a list through its whole length.</summary>
        public const float MaximumSpeed = 6f;

        // A frame that took longer than this is treated as this long, so a stall does not make the list jump.
        private const double LongestStepMs = 250.0;

        private readonly List<(double Time, float Y)> samples = new();
        private DragPhase phase;
        private Vector2 pressPoint;
        private float lastY;
        private bool pressStoppedGlide;
        private float glideSpeed;

        /// <summary>Where the model is now.</summary>
        public DragPhase Phase => phase;

        /// <summary>Where the current press went down.</summary>
        public Vector2 PressPoint => pressPoint;

        /// <summary>Whether the button is down on the list (a click that may still turn into a drag, or a drag).</summary>
        public bool IsHeld => phase is DragPhase.Pressed or DragPhase.Dragging;

        /// <summary>The glide's speed in units per millisecond, positive when the list moves with the pointer going down.</summary>
        public float GlideSpeed => phase == DragPhase.Gliding ? glideSpeed : 0f;

        /// <summary>The left button went down at <paramref name="point"/>. A glide in progress stops.</summary>
        public void Press(Vector2 point, double timeMs)
        {
            // A window of no size maps every point to NaN; there is nothing to scroll by, and no press to hold.
            if (float.IsNaN(point.Y)) return;
            pressStoppedGlide = phase == DragPhase.Gliding;
            glideSpeed = 0f;
            pressPoint = point;
            lastY = point.Y;
            samples.Clear();
            samples.Add((timeMs, point.Y));
            phase = DragPhase.Pressed;
        }

        /// <summary>
        /// The pointer moved to <paramref name="point"/> while the button may be down. Returns how far the list follows the
        /// pointer along the axis since the last call (positive when the pointer went down); zero until the press has
        /// become a drag, and the drag starts from the point where it crossed <see cref="StartDistance"/>, so the list does
        /// not jump.
        /// </summary>
        public float Move(Vector2 point, double timeMs)
        {
            if (float.IsNaN(point.Y)) return 0f;
            if (phase == DragPhase.Pressed)
            {
                float travelled = point.Y - pressPoint.Y;
                if (MathF.Abs(travelled) <= StartDistance)
                {
                    Record(point.Y, timeMs);
                    return 0f;
                }
                phase = DragPhase.Dragging;
                lastY = pressPoint.Y + MathF.Sign(travelled) * StartDistance;
            }
            if (phase != DragPhase.Dragging) return 0f;

            float delta = point.Y - lastY;
            lastY = point.Y;
            Record(point.Y, timeMs);
            return delta;
        }

        /// <summary>
        /// The button went up at <paramref name="point"/>. A drag released fast enough starts a glide; a press that never
        /// became a drag is a click, unless it only stopped a glide.
        /// </summary>
        public DragOutcome Release(Vector2 point, double timeMs)
        {
            switch (phase)
            {
                case DragPhase.Pressed:
                    phase = DragPhase.Idle;
                    return pressStoppedGlide ? DragOutcome.Stopped : DragOutcome.Click;
                case DragPhase.Dragging:
                    if (!float.IsNaN(point.Y)) Record(point.Y, timeMs);
                    float speed = Math.Clamp(SpeedAt(timeMs), -MaximumSpeed, MaximumSpeed);
                    if (MathF.Abs(speed) >= MinimumGlideSpeed)
                    {
                        glideSpeed = speed;
                        phase = DragPhase.Gliding;
                    }
                    else
                    {
                        phase = DragPhase.Idle;
                    }
                    return DragOutcome.Dragged;
                default:
                    return DragOutcome.None;
            }
        }

        /// <summary>
        /// Moves the glide on by <paramref name="elapsedMs"/> and returns the distance covered (positive when the list moves
        /// with the pointer going down); zero unless the model is gliding. The distance is the exact integral of the decaying
        /// speed, so many short steps and one long step cover the same ground.
        /// </summary>
        public float Advance(double elapsedMs)
        {
            if (phase != DragPhase.Gliding) return 0f;
            // A clock that gave no time counts as no time passing, so the glide cannot become NaN and stay so.
            double step = double.IsNaN(elapsedMs) ? 0.0 : Math.Clamp(elapsedMs, 0.0, LongestStepMs);
            double keep = Math.Exp(-step / GlideTimeConstantMs);
            float distance = (float)(glideSpeed * GlideTimeConstantMs * (1.0 - keep));
            glideSpeed = (float)(glideSpeed * keep);
            if (MathF.Abs(glideSpeed) < RestSpeed)
            {
                glideSpeed = 0f;
                phase = DragPhase.Idle;
            }
            return distance;
        }

        /// <summary>Ends a glide at once, as when the list reached its end; a press or a drag in progress is left alone.</summary>
        public void StopGlide()
        {
            if (phase != DragPhase.Gliding) return;
            glideSpeed = 0f;
            phase = DragPhase.Idle;
        }

        /// <summary>Forgets everything, as when the list this model scrolls is replaced.</summary>
        public void Cancel()
        {
            phase = DragPhase.Idle;
            glideSpeed = 0f;
            pressStoppedGlide = false;
            samples.Clear();
        }

        private void Record(float y, double timeMs)
        {
            samples.Add((timeMs, y));
            // Samples older than the window never count again, so the buffer stays small however long a drag lasts.
            int stale = 0;
            while (stale < samples.Count - 1 && samples[stale].Time < timeMs - VelocityWindowMs) stale++;
            if (stale > 0) samples.RemoveRange(0, stale);
        }

        /// <summary>The pointer's speed over the window ending at <paramref name="timeMs"/>; zero when it was not moving, or there are too few samples to tell.</summary>
        private float SpeedAt(double timeMs)
        {
            double cutoff = timeMs - VelocityWindowMs;
            int first = -1;
            for (int i = 0; i < samples.Count; i++)
            {
                if (samples[i].Time >= cutoff)
                {
                    first = i;
                    break;
                }
            }
            if (first < 0 || first >= samples.Count - 1) return 0f;
            var (startTime, startY) = samples[first];
            var (endTime, endY) = samples[^1];
            double span = endTime - startTime;
            return span < 1.0 ? 0f : (float)((endY - startY) / span);
        }
    }
}
