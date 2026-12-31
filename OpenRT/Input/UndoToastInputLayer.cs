using System;
using System.Numerics;
using OpenRT.UI.Notifications;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// The pointer side of the action toast: open only while the toast shows and taking the pointer only over its card, so
    /// everything else reaches the layers below as if it were not there. Pointing at the card holds the toast's timer, pointing
    /// at its button lights the button, a press on the button runs the toast's action, and any other press on the card is kept
    /// from the layer under it. It takes no focus. The toast's Ctrl+Z belongs first to a screen with an undo of its own; one
    /// that has no use for it leaves it here, so the hint holds after the screen that showed the toast has closed.
    /// </summary>
    public sealed class UndoToastInputLayer : InputLayer
    {
        private readonly NotificationOverlay overlay;
        private readonly Func<Vector2> windowSize;

        /// <param name="overlay">The overlay whose action toast this layer serves.</param>
        /// <param name="windowSize">The window's size in window units, read for every event: the toast is drawn on a canvas that follows it.</param>
        public UndoToastInputLayer(NotificationOverlay overlay, Func<Vector2> windowSize)
        {
            this.overlay = overlay;
            this.windowSize = windowSize;
        }

        public override bool IsOpen => overlay.HasActionToast;

        public override bool Contains(Vector2 point) => HitAt(point) != ActionToastHitKind.Outside;

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            var hit = HitAt(point);
            overlay.ActionPointerMoved(hit != ActionToastHitKind.Outside, hit == ActionToastHitKind.Button);
            return hit != ActionToastHitKind.Outside;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            var hit = HitAt(point);
            if (hit == ActionToastHitKind.Outside) return false;
            if (hit == ActionToastHitKind.Button)
            {
                overlay.InvokeAction();
                MenuClick.Ask();
            }
            return true;
        }

        public override bool HandleUnusedKeyDown(in TimestampedKeyEvent e)
        {
            if (e.Repeat || e.Key != Key.Z) return false;
            if (!e.Modifiers.HasFlag(ModifierKeys.Control) || e.Modifiers.HasFlag(ModifierKeys.Shift)) return false;
            bool acted = overlay.InvokeAction();
            if (acted) MenuClick.Ask();
            return acted;
        }

        private ActionToastHitKind HitAt(Vector2 point)
        {
            var size = windowSize();
            return NotificationOverlay.Hit(overlay.ActionRects, point, size.X, size.Y);
        }
    }
}
