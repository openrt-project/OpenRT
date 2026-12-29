using System;
using System.Numerics;
using OpenRT.UI.Notifications;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Input for the notice toast: open only while the notice shows, and taking the pointer only over its card, so everything
    /// else reaches the layers below. It takes no focus. Ctrl+U runs the notice's button and Ctrl+D dismisses it, where the
    /// screen under it has no use of its own for the key.
    /// </summary>
    public sealed class NoticeToastInputLayer : InputLayer
    {
        private readonly NotificationOverlay overlay;
        private readonly Func<Vector2> windowSize;

        /// <param name="overlay">The overlay whose notice this layer serves.</param>
        /// <param name="windowSize">The window's size in window units, read for every event: the toast is drawn on a canvas that follows it.</param>
        public NoticeToastInputLayer(NotificationOverlay overlay, Func<Vector2> windowSize)
        {
            this.overlay = overlay;
            this.windowSize = windowSize;
        }

        public override bool IsOpen => overlay.HasNotice;

        public override bool Contains(Vector2 point) => HitAt(point) != NoticeToastHitKind.Outside;

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            var hit = HitAt(point);
            overlay.NoticePointerMoved(hit != NoticeToastHitKind.Outside, hit == NoticeToastHitKind.Button, hit == NoticeToastHitKind.Dismiss);
            return hit != NoticeToastHitKind.Outside;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            var hit = HitAt(point);
            if (hit == NoticeToastHitKind.Outside) return false;
            if (hit == NoticeToastHitKind.Button) overlay.InvokeNotice();
            else if (hit == NoticeToastHitKind.Dismiss) overlay.DismissNotice();
            if (hit is NoticeToastHitKind.Button or NoticeToastHitKind.Dismiss) MenuClick.Ask();
            return true;
        }

        public override bool HandleUnusedKeyDown(in TimestampedKeyEvent e)
        {
            // Control alone: Windows reports AltGr, which types letters such as ú, as Control and Alt together.
            if (e.Repeat || e.Modifiers != ModifierKeys.Control) return false;
            bool acted = e.Key switch
            {
                Key.U => overlay.InvokeNotice(),
                Key.D => overlay.DismissNotice(),
                _ => false
            };
            if (acted) MenuClick.Ask();
            return acted;
        }

        private NoticeToastHitKind HitAt(Vector2 point)
        {
            var size = windowSize();
            return NotificationOverlay.Hit(overlay.NoticeRects, point, size.X, size.Y);
        }
    }
}
