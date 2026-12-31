using System.Numerics;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// One consumer of input in an <see cref="InputStack"/>: a screen, an overlay or a part of one. Every handler returns
    /// whether the layer used the event; an unused event goes on to the layer below, unless this layer is modal. Points
    /// are in window units; a layer that draws on a canvas maps them itself.
    /// <para>
    /// A layer takes part only while <see cref="IsOpen"/> is true, and that is read for every event, so a layer opened
    /// by one event receives the next. All members are called on the update thread.
    /// </para>
    /// </summary>
    public abstract class InputLayer
    {
        /// <summary>Whether the layer is shown and takes input. A layer that is not open is skipped for every event.</summary>
        public virtual bool IsOpen => true;

        /// <summary>
        /// Whether nothing below this layer receives key presses, text, pointer events or the wheel while it is open
        /// (releases still reach the layers below; see <see cref="InputStack.KeyUp"/>).
        /// </summary>
        public virtual bool IsModal => false;

        /// <summary>Whether Esc closes the layer when it does not use the key itself; <see cref="Close"/> then runs.</summary>
        public virtual bool IsClosable => false;

        /// <summary>
        /// Whether a pointer press outside <see cref="Contains"/> closes the layer through <see cref="Close"/>. The press
        /// is consumed: it does not reach this layer or any below. Any outside press that reaches the layer closes it,
        /// including one a higher non-modal layer passed on; a modal layer above keeps the press from reaching it.
        /// </summary>
        public virtual bool LightDismiss => false;

        /// <summary>
        /// Whether <paramref name="point"/> is over the layer's panel. It decides a light dismiss and which layer
        /// receives the wheel, so a layer that is light-dismissed or takes the wheel without being modal must override it.
        /// </summary>
        public virtual bool Contains(Vector2 point) => false;

        /// <summary>Closes the layer so that <see cref="IsOpen"/> is false afterwards; called by Esc and by a light dismiss.</summary>
        public virtual void Close()
        {
        }

        /// <summary>A key went down (or auto-repeated).</summary>
        public virtual bool HandleKeyDown(in TimestampedKeyEvent e) => false;

        /// <summary>
        /// A press that no layer used on its way down the stack, offered to every open one: for a shortcut that works on any
        /// screen with no use of its own for the key, a modal one included.
        /// </summary>
        public virtual bool HandleUnusedKeyDown(in TimestampedKeyEvent e) => false;

        /// <summary>A key was released.</summary>
        public virtual bool HandleKeyUp(in TimestampedKeyEvent e) => false;

        /// <summary>A character the keyboard layout produced.</summary>
        public virtual bool HandleText(char character) => false;

        /// <summary>The left button went down at <paramref name="point"/>. <paramref name="timestampMs"/> is when the window reported it, on the clock of the key events.</summary>
        public virtual bool HandlePointerDown(Vector2 point, double timestampMs) => false;

        /// <summary>
        /// The left button went down at <paramref name="point"/> with <paramref name="modifiers"/> held. Defaults to
        /// <see cref="HandlePointerDown(Vector2, double)"/> for layers that do not depend on modifier keys.
        /// </summary>
        public virtual bool HandlePointerDown(Vector2 point, double timestampMs, ModifierKeys modifiers) => HandlePointerDown(point, timestampMs);

        /// <summary>
        /// The pointer moved to <paramref name="point"/>; sent for each movement the window reported, in order with the
        /// button events, so a layer sees a drag as the press, the moves and the release. Only layers the stack reaches
        /// receive it, as with a press.
        /// </summary>
        public virtual bool HandlePointerMove(Vector2 point, double timestampMs) => false;

        /// <summary>The left button went up at <paramref name="point"/>; every open layer receives it.</summary>
        public virtual void HandlePointerUp(Vector2 point, double timestampMs)
        {
        }

        /// <summary>The right button went down at <paramref name="point"/>. A layer that has no use for it leaves it unused, so it reaches no layer under a modal one.</summary>
        public virtual bool HandleSecondaryPointerDown(Vector2 point, double timestampMs) => false;

        /// <summary>The wheel turned by <paramref name="notches"/> (positive is up) with the pointer at <paramref name="point"/>.</summary>
        public virtual bool HandleWheel(float notches, Vector2 point) => false;

        /// <summary>
        /// The wheel turned by <paramref name="notches"/> with <paramref name="modifiers"/> held. Defaults to
        /// <see cref="HandleWheel(float, Vector2)"/> for layers that do not depend on modifier keys.
        /// </summary>
        public virtual bool HandleWheel(float notches, Vector2 point, ModifierKeys modifiers) => HandleWheel(notches, point);

        /// <summary>
        /// A wheel turn as the stack's root sees it, before any layer: with the modifier keys held and the time the window
        /// reported it. Only the root is asked; the layers receive the turn through <see cref="HandleWheel"/> if the root leaves it.
        /// </summary>
        public virtual bool HandleRootWheel(float notches, Vector2 point, ModifierKeys modifiers, double timestampMs) => false;
    }
}
