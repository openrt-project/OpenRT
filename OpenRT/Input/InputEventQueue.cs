using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Veldrid;

namespace OpenRT.Input
{
    public readonly struct TimestampedKeyEvent
    {
        public Key Key { get; }
        public bool Down { get; }
        public ModifierKeys Modifiers { get; }
        public double TimestampMs { get; }

        /// <summary>An auto-repeat press generated while the key is held, not a new press.</summary>
        public bool Repeat { get; }

        public TimestampedKeyEvent(Key key, bool down, ModifierKeys modifiers, double timestampMs, bool repeat = false)
        {
            Key = key;
            Down = down;
            Modifiers = modifiers;
            TimestampMs = timestampMs;
            Repeat = repeat;
        }
    }

    /// <summary>A character the keyboard layout produced, with the moment it was typed.</summary>
    /// <param name="Repeat">Whether a held key's auto-repeat produced it rather than a fresh press.</param>
    public readonly record struct TimestampedTextEvent(char Character, double TimestampMs, bool Repeat);

    /// <summary>A mouse event is a button changing state or the pointer moving; both carry the pointer's position then.</summary>
    public enum MouseEventKind
    {
        Button,
        Move
    }

    public readonly struct TimestampedMouseEvent
    {
        public MouseEventKind Kind { get; }

        /// <summary>The button that changed; meaningless for a <see cref="MouseEventKind.Move"/>.</summary>
        public MouseButton Button { get; }

        /// <summary>Whether the button went down; false for a release and for a <see cref="MouseEventKind.Move"/>.</summary>
        public bool Down { get; }

        /// <summary>The pointer's window position when the event happened (to the precision of one window pump).</summary>
        public Vector2 Position { get; }

        public double TimestampMs { get; }

        /// <summary>The modifier keys held when the button changed; <see cref="ModifierKeys.None"/> for moves.</summary>
        public ModifierKeys Modifiers { get; }

        public TimestampedMouseEvent(MouseButton button, bool down, Vector2 position, double timestampMs, ModifierKeys modifiers = ModifierKeys.None)
        {
            Kind = MouseEventKind.Button;
            Button = button;
            Down = down;
            Position = position;
            TimestampMs = timestampMs;
            Modifiers = modifiers;
        }

        private TimestampedMouseEvent(Vector2 position, double timestampMs)
        {
            Kind = MouseEventKind.Move;
            Button = default;
            Down = false;
            Position = position;
            TimestampMs = timestampMs;
            Modifiers = ModifierKeys.None;
        }

        /// <summary>The pointer moved to <paramref name="position"/>.</summary>
        public static TimestampedMouseEvent Move(Vector2 position, double timestampMs) => new(position, timestampMs);
    }

    public readonly struct TimestampedScrollEvent
    {
        public float WheelDelta { get; }
        public Vector2 Position { get; }
        public double TimestampMs { get; }

        /// <summary>The modifier keys held when the wheel turned; the window reports the wheel without them, so the game reads them when it queues the event.</summary>
        public ModifierKeys Modifiers { get; }

        public TimestampedScrollEvent(float wheelDelta, Vector2 position, double timestampMs, ModifierKeys modifiers = ModifierKeys.None)
        {
            WheelDelta = wheelDelta;
            Position = position;
            TimestampMs = timestampMs;
            Modifiers = modifiers;
        }
    }

    public class InputEventQueue
    {
        private readonly ConcurrentQueue<TimestampedKeyEvent> keyEvents = new();
        private readonly ConcurrentQueue<TimestampedMouseEvent> mouseEvents = new();
        private readonly ConcurrentQueue<TimestampedScrollEvent> scrollEvents = new();
        private readonly ConcurrentQueue<TimestampedTextEvent> typedCharacters = new();

        /// <summary>
        /// A character the keyboard layout produced (shift and dead keys applied), for text fields such as search and for typing
        /// sections, which need the moment it was typed and whether it came from a held key.
        /// </summary>
        public void EnqueueText(char character, double timestampMs = 0.0, bool repeat = false) =>
            typedCharacters.Enqueue(new TimestampedTextEvent(character, timestampMs, repeat));

        /// <summary>Moves the typed characters into <paramref name="target"/>, in typing order.</summary>
        public void DequeueText(List<TimestampedTextEvent> target)
        {
            target.Clear();
            while (typedCharacters.TryDequeue(out var typed)) target.Add(typed);
        }

        public void EnqueueKey(Key key, bool down, ModifierKeys modifiers, double timestampMs, bool repeat = false)
        {
            keyEvents.Enqueue(new TimestampedKeyEvent(key, down, modifiers, timestampMs, repeat));
        }

        public void EnqueueMouse(MouseButton button, bool down, Vector2 position, double timestampMs, ModifierKeys modifiers = ModifierKeys.None)
        {
            mouseEvents.Enqueue(new TimestampedMouseEvent(button, down, position, timestampMs, modifiers));
        }

        /// <summary>
        /// The pointer moved. Moves share the queue with the buttons, so the update thread sees a press, the movement
        /// after it and the release in the order they happened, each at its own position.
        /// </summary>
        public void EnqueueMove(Vector2 position, double timestampMs)
        {
            mouseEvents.Enqueue(TimestampedMouseEvent.Move(position, timestampMs));
        }

        public void EnqueueScroll(float wheelDelta, Vector2 position, double timestampMs, ModifierKeys modifiers = ModifierKeys.None)
        {
            scrollEvents.Enqueue(new TimestampedScrollEvent(wheelDelta, position, timestampMs, modifiers));
        }

        public void DequeueAll(
            List<TimestampedKeyEvent> targetKeys,
            List<TimestampedMouseEvent> targetMouse,
            List<TimestampedScrollEvent> targetScroll)
        {
            targetKeys.Clear();
            targetMouse.Clear();
            targetScroll.Clear();

            while (keyEvents.TryDequeue(out var ke))
                targetKeys.Add(ke);

            while (mouseEvents.TryDequeue(out var me))
                targetMouse.Add(me);

            while (scrollEvents.TryDequeue(out var se))
                targetScroll.Add(se);
        }

        public void Clear()
        {
            while (keyEvents.TryDequeue(out _)) { }
            while (mouseEvents.TryDequeue(out _)) { }
            while (scrollEvents.TryDequeue(out _)) { }
        }
    }
}
