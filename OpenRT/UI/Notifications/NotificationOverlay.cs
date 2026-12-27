using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Notifications
{
    public enum ToastType
    {
        Info,
        Success,
        Warning
    }

    /// <summary>A toast's text in the lines it is drawn in, the toast's width and the height that holds them (made once, on the draw thread).</summary>
    public sealed class ToastLines
    {
        public IReadOnlyList<string> Title { get; }
        public IReadOnlyList<string> Body { get; }
        public float Height { get; }
        public float Width { get; }

        public ToastLines(IReadOnlyList<string> title, IReadOnlyList<string> body, float width = ToastMetrics.Width)
        {
            Title = title;
            Body = body;
            Width = width;
            Height = ToastMetrics.Height(title.Count, body.Count);
        }
    }

    /// <summary>What a point is over on the action toast.</summary>
    public enum ActionToastHitKind
    {
        /// <summary>Not over the toast.</summary>
        Outside,

        /// <summary>Over the toast, but not over its button.</summary>
        Card,

        /// <summary>Over the toast's button.</summary>
        Button
    }

    /// <summary>Where the action toast was drawn, in the toast canvas's units (the window divided by the 1080p scale).</summary>
    public readonly record struct ActionToastRects(RectangleF Card, RectangleF Button);

    /// <summary>What a point is over on the notice toast.</summary>
    public enum NoticeToastHitKind
    {
        /// <summary>Not over the toast.</summary>
        Outside,

        /// <summary>Over the toast, but over neither button.</summary>
        Card,

        /// <summary>Over the toast's action button.</summary>
        Button,

        /// <summary>Over the button that dismisses the toast.</summary>
        Dismiss
    }

    /// <summary>Where the notice toast was drawn, in the toast canvas's units.</summary>
    public readonly record struct NoticeToastRects(RectangleF Card, RectangleF Button, RectangleF Dismiss);

    /// <summary>
    /// A toast with a button and the key that does the same. It lives longer than the others, stops ageing while the pointer is
    /// over it, and there is at most one at a time.
    /// </summary>
    public class ActionToast : NotificationToast
    {
        public string ButtonLabel { get; init; } = "";
        public string KeyHint { get; init; } = "";
        public Action OnAction { get; init; } = static () => { };

        /// <summary>What posted the toast, so that it can take its own toast back; null for one nobody takes back.</summary>
        public object? Owner { get; init; }

        /// <summary>Whether the pointer is over the toast; set by the input layer and read by the update thread to hold the timer.</summary>
        public volatile bool CardHovered;

        /// <summary>Whether the pointer is over the button; set by the input layer and read by the draw thread for the hover look.</summary>
        public volatile bool ButtonHovered;
    }

    /// <summary>
    /// Something the game has to tell of its own accord: an action toast with a second button that dismisses it. There is at most
    /// one, it stands apart from the undo toast, and neither replaces the other. Each button has a key of its own.
    /// </summary>
    public sealed class NoticeToast : ActionToast
    {
        public string DismissLabel { get; init; } = "";
        public string DismissKeyHint { get; init; } = "";
        public Action OnDismiss { get; init; } = static () => { };

        /// <summary>Runs when the toast has had its time without either button being used.</summary>
        public Action OnExpired { get; init; } = static () => { };

        /// <summary>Whether the pointer is over the button that dismisses; as <see cref="ActionToast.ButtonHovered"/>.</summary>
        public volatile bool DismissHovered;
    }

    public class NotificationToast
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public ToastType Type { get; set; } = ToastType.Info;
        public double SpawnTime { get; set; }
        public double DurationMs { get; set; } = 2400.0;

        /// <summary>The wrapped text; null until the draw thread has measured it.</summary>
        public volatile ToastLines? Lines;

        /// <summary>Distance from the stack's bottom edge to this toast's bottom edge, and where it is heading.</summary>
        public float TargetOffset { get; set; }
        public float CurrentOffset { get; set; }

        /// <summary>How far the toast still has to slide in from the right edge.</summary>
        public float Slide { get; set; }

        /// <summary>Set once the update thread has given the toast its first slot; a toast is not drawn before.</summary>
        public volatile bool Placed;
    }

    /// <summary>
    /// Toasts in the bottom right corner, drawn as kit panels on a canvas of 1080p units that fills the window. The newest
    /// toast sits in the corner and older ones stack above it.
    /// </summary>
    public class NotificationOverlay : CompositeDrawable
    {
        private const int MaxToasts = 5;
        private const double SlideHalfTimeMs = 40.0;

        // The size UiPainter.Button sets its label in.
        private const float ActionLabelSize = 16f;

        // Canvas units: half a unit is at most a pixel up to 4K, so a toast that close to its slot looks at rest.
        private const float RestDistance = 0.5f;

        private readonly Func<VeldridRenderer, UiSkin> theme;
        private readonly List<NotificationToast> activeToasts = new();
        private readonly List<NotificationToast> drawList = new();
        private readonly object toastLock = new();
        private double lastUpdateTime = double.NaN;
        private ActionToastRects? actionRects;
        private NoticeToastRects? noticeRects;

        /// <summary>
        /// How far from the canvas's bottom edge (1080p units) the stack must stay clear of something drawn there, such as
        /// the performance readout; the skin's screen margin applies when it is larger. Set by the draw thread.
        /// </summary>
        public float ReservedBottom { get; set; }

        /// <summary>The smallest text size the last draw used, in 1080p units.</summary>
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        /// <param name="theme">The kit skin toasts are drawn in, resolved on the draw thread.</param>
        public NotificationOverlay(Func<VeldridRenderer, UiSkin> theme)
        {
            this.theme = theme;
            RelativeSizeAxes = Axes.Both;
            Size = Vector2.One;
        }

        /// <summary>Shows a plain toast for <paramref name="durationMs"/>; a longer text needs longer than the default.</summary>
        public void Post(string title, string description, ToastType type = ToastType.Info, double durationMs = 2400.0)
        {
            lock (toastLock)
            {
                var toast = new NotificationToast
                {
                    Title = title,
                    Description = description,
                    Type = type,
                    SpawnTime = -1, // stamped on first update
                    DurationMs = durationMs
                };
                activeToasts.Insert(0, toast);

                // The cap counts the plain toasts only: the action toast carries a button the user may still reach for, so a
                // burst of plain toasts must not push it out.
                int plain = 0;
                foreach (var other in activeToasts)
                {
                    if (other is not ActionToast) plain++;
                }
                if (plain > MaxToasts)
                {
                    for (int i = activeToasts.Count - 1; i >= 0; i--)
                    {
                        if (activeToasts[i] is ActionToast) continue;
                        activeToasts.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Shows the action toast: <paramref name="title"/> and <paramref name="description"/> on one line each, a button labeled
        /// <paramref name="buttonLabel"/> and the key hint <paramref name="keyHint"/> at the right. It replaces the action toast
        /// that is showing, whose action never runs. The toast lasts <see cref="ToastMetrics.ActionDurationMs"/>, counted only
        /// while the pointer is not over it, and joins the stack as the newest toast. An <paramref name="owner"/> can withdraw it
        /// with <see cref="DismissActionOf"/>. Safe to call from any thread.
        /// </summary>
        public void PostAction(string title, string description, string buttonLabel, string keyHint, Action onAction, object? owner = null)
        {
            lock (toastLock)
            {
                RemoveActionToast();
                activeToasts.Insert(0, new ActionToast
                {
                    Title = title,
                    Description = description,
                    Type = ToastType.Info,
                    SpawnTime = -1, // stamped on first update
                    DurationMs = ToastMetrics.ActionDurationMs,
                    ButtonLabel = buttonLabel,
                    KeyHint = keyHint,
                    OnAction = onAction,
                    Owner = owner
                });
            }
        }

        /// <summary>Whether the action toast is showing (update thread; it is the input layer's reason to be open).</summary>
        public bool HasActionToast
        {
            get
            {
                lock (toastLock)
                {
                    return FindActionToast() != null;
                }
            }
        }

        /// <summary>
        /// Takes the action toast down and runs its action on the calling thread, after the toast is gone, so an action that
        /// posts another action toast is not undone by this call. Returns false, and runs nothing, when none is showing.
        /// </summary>
        public bool InvokeAction()
        {
            ActionToast? toast;
            lock (toastLock)
            {
                toast = RemoveActionToast();
            }
            if (toast == null) return false;
            toast.OnAction();
            return true;
        }

        /// <summary>Takes the action toast down without running its action; returns whether one was showing.</summary>
        public bool DismissAction()
        {
            lock (toastLock)
            {
                return RemoveActionToast() != null;
            }
        }

        /// <summary>
        /// As <see cref="DismissAction"/>, but only for the toast <paramref name="owner"/> posted: another's stays.
        /// </summary>
        public bool DismissActionOf(object owner)
        {
            lock (toastLock)
            {
                if (FindActionToast() is not { } toast || !ReferenceEquals(toast.Owner, owner)) return false;
                return RemoveActionToast() != null;
            }
        }

        /// <summary>Whether the action toast that is showing is the one <paramref name="owner"/> posted, so that its action can still run.</summary>
        public bool HasActionOf(object owner)
        {
            lock (toastLock)
            {
                return FindActionToast() is { } toast && ReferenceEquals(toast.Owner, owner);
            }
        }

        /// <summary>Tells the action toast where the pointer is, for the timer's hold and the button's hover look (update thread).</summary>
        public void ActionPointerMoved(bool overCard, bool overButton)
        {
            lock (toastLock)
            {
                if (FindActionToast() is not { } toast) return;
                toast.CardHovered = overCard;
                toast.ButtonHovered = overButton;
            }
        }

        /// <summary>
        /// Where the draw thread last drew the action toast's card and button; null while none is on the screen. Written by the
        /// draw thread, read by the input layer. A struct under the toast lock, so publishing it every frame allocates nothing.
        /// </summary>
        public ActionToastRects? ActionRects
        {
            get
            {
                lock (toastLock)
                {
                    return actionRects;
                }
            }
            set
            {
                lock (toastLock)
                {
                    actionRects = value;
                }
            }
        }

        /// <summary>
        /// What a pointer at <paramref name="windowPoint"/> is over on the action toast drawn at <paramref name="rects"/>, for a
        /// window of the given size, both in window units. The toast canvas is the window divided by the scale that fits
        /// 1920 by 1080 into it, with no letterbox margins, which is the volume control's canvas too.
        /// </summary>
        public static ActionToastHitKind Hit(ActionToastRects? rects, Vector2 windowPoint, float windowWidth, float windowHeight)
        {
            if (rects is not { } drawn || windowWidth <= 0f || windowHeight <= 0f) return ActionToastHitKind.Outside;
            var canvasPoint = windowPoint / VolumeControlLayout.CanvasScale(windowWidth, windowHeight);
            if (!drawn.Card.Contains(canvasPoint)) return ActionToastHitKind.Outside;
            return drawn.Button.Contains(canvasPoint) ? ActionToastHitKind.Button : ActionToastHitKind.Card;
        }

        // The undo toast only: what posts and runs one never means the notice.
        private ActionToast? FindActionToast()
        {
            foreach (var toast in activeToasts)
            {
                if (toast is ActionToast action and not NoticeToast) return action;
            }
            return null;
        }

        private NoticeToast? FindNotice()
        {
            foreach (var toast in activeToasts)
            {
                if (toast is NoticeToast notice) return notice;
            }
            return null;
        }

        private NoticeToast? RemoveNotice()
        {
            var notice = FindNotice();
            if (notice != null) activeToasts.Remove(notice);
            return notice;
        }

        private ActionToast? RemoveActionToast()
        {
            var toast = FindActionToast();
            if (toast != null) activeToasts.Remove(toast);
            return toast;
        }

        /// <summary>
        /// Shows <paramref name="notice"/> in place of a notice already showing. It lasts
        /// <see cref="ToastMetrics.ActionDurationMs"/>, counted only while the pointer is not over it. Safe to call from any
        /// thread.
        /// </summary>
        public void PostNotice(NoticeToast notice)
        {
            ArgumentNullException.ThrowIfNull(notice);
            notice.SpawnTime = -1; // stamped on first update
            notice.DurationMs = ToastMetrics.ActionDurationMs;
            lock (toastLock)
            {
                RemoveNotice();
                activeToasts.Insert(0, notice);
            }
        }

        /// <summary>Whether the notice toast is showing.</summary>
        public bool HasNotice
        {
            get
            {
                lock (toastLock)
                {
                    return FindNotice() != null;
                }
            }
        }

        /// <summary>Takes the notice down and runs its action; returns false, and runs nothing, when none is showing.</summary>
        public bool InvokeNotice()
        {
            NoticeToast? notice;
            lock (toastLock)
            {
                notice = RemoveNotice();
            }
            notice?.OnAction();
            return notice != null;
        }

        /// <summary>Takes the notice down as dismissed; returns false, and runs nothing, when none is showing.</summary>
        public bool DismissNotice()
        {
            NoticeToast? notice;
            lock (toastLock)
            {
                notice = RemoveNotice();
            }
            notice?.OnDismiss();
            return notice != null;
        }

        /// <summary>Takes the notice down and runs nothing, for a screen it has no place on.</summary>
        public void WithdrawNotice()
        {
            lock (toastLock)
            {
                if (RemoveNotice() != null) noticeRects = null;
            }
        }

        /// <summary>Tells the notice where the pointer is, for the timer's hold and the buttons' hover look (update thread).</summary>
        public void NoticePointerMoved(bool overCard, bool overButton, bool overDismiss)
        {
            lock (toastLock)
            {
                if (FindNotice() is not { } notice) return;
                notice.CardHovered = overCard;
                notice.ButtonHovered = overButton;
                notice.DismissHovered = overDismiss;
            }
        }

        /// <summary>Where the draw thread last drew the notice; null while none is on the screen. As <see cref="ActionRects"/>.</summary>
        public NoticeToastRects? NoticeRects
        {
            get
            {
                lock (toastLock)
                {
                    return noticeRects;
                }
            }
            set
            {
                lock (toastLock)
                {
                    noticeRects = value;
                }
            }
        }

        /// <summary>As <see cref="Hit(ActionToastRects?, Vector2, float, float)"/>, for the notice.</summary>
        public static NoticeToastHitKind Hit(NoticeToastRects? rects, Vector2 windowPoint, float windowWidth, float windowHeight)
        {
            if (rects is not { } drawn || windowWidth <= 0f || windowHeight <= 0f) return NoticeToastHitKind.Outside;
            var canvasPoint = windowPoint / VolumeControlLayout.CanvasScale(windowWidth, windowHeight);
            if (!drawn.Card.Contains(canvasPoint)) return NoticeToastHitKind.Outside;
            if (drawn.Button.Contains(canvasPoint)) return NoticeToastHitKind.Button;
            return drawn.Dismiss.Contains(canvasPoint) ? NoticeToastHitKind.Dismiss : NoticeToastHitKind.Card;
        }

        /// <summary>Drops every toast at once (visual snapshots start each shot from an empty stack).</summary>
        public void DismissAll()
        {
            lock (toastLock)
            {
                activeToasts.Clear();
            }
            ActionRects = null;
            NoticeRects = null;
        }

        public override void Update(double currentTime, double elapsedFrameTime)
        {
            base.Update(currentTime, elapsedFrameTime);

            // The frame clock caps the elapsed frame time but not the current time, so after a stall the two differ; the age
            // of a held toast must stand still for the whole stall.
            double sinceLastUpdate = double.IsNaN(lastUpdateTime) ? elapsedFrameTime : Math.Max(0.0, currentTime - lastUpdateTime);
            lastUpdateTime = currentTime;

            NoticeToast? expired = null;
            lock (toastLock)
            {
                for (int i = activeToasts.Count - 1; i >= 0; i--)
                {
                    var toast = activeToasts[i];
                    if (toast.SpawnTime < 0) toast.SpawnTime = currentTime;
                    // Moving the spawn time forward by the time since the last update keeps the age where it was.
                    else if (toast is ActionToast { CardHovered: true }) toast.SpawnTime += sinceLastUpdate;
                    if (currentTime - toast.SpawnTime <= toast.DurationMs) continue;
                    activeToasts.RemoveAt(i);
                    if (toast is NoticeToast notice) expired = notice;
                }

                // Index 0 is the newest toast and takes the corner; each older one sits above the toasts newer than it.
                float stack = 0f;
                foreach (var toast in activeToasts)
                {
                    var lines = toast.Lines;
                    if (lines == null) continue;

                    // Hover is known only from pointer moves, so a still pointer stays "over" a toast that has moved away from it.
                    if (toast is ActionToast { Placed: true } moved && moved.TargetOffset != stack)
                    {
                        moved.CardHovered = false;
                        moved.ButtonHovered = false;
                        if (moved is NoticeToast movedNotice) movedNotice.DismissHovered = false;
                    }
                    toast.TargetOffset = stack;
                    if (!toast.Placed)
                    {
                        toast.CurrentOffset = stack;
                        toast.Slide = lines.Width + 80f;
                        toast.Placed = true;
                    }
                    else
                    {
                        toast.CurrentOffset = (float)Interpolation.DampContinuously(toast.CurrentOffset, stack, SlideHalfTimeMs, elapsedFrameTime);
                    }
                    toast.Slide = (float)Interpolation.DampContinuously(toast.Slide, 0.0, SlideHalfTimeMs, elapsedFrameTime);
                    stack += lines.Height + ToastMetrics.Gap;
                }
            }
            // Outside the lock, as the buttons' actions run.
            expired?.OnExpired();
        }

        public override void Draw(VeldridRenderer renderer)
        {
            lock (toastLock)
            {
                if (activeToasts.Count == 0)
                {
                    ActionRects = null;
                    NoticeRects = null;
                    return;
                }
                drawList.Clear();
                drawList.AddRange(activeToasts);
            }

            var skin = theme(renderer);

            // The canvas fills the window and its units are the 1080p units the kit draws in, so a toast keeps the kit's
            // proportions at any window size and still sits in the window's own corner.
            float scale = VeldridRenderer.Letterbox(renderer.ViewportWidth, renderer.ViewportHeight, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight).Scale;
            float width = renderer.ViewportWidth / scale, height = renderer.ViewportHeight / scale;
            renderer.SetVirtualViewport(width, height);
            var p = new UiPainter(renderer, skin);
            UiPainter.ResetTextSizeTracking();

            float margin = skin.Shape.Margin;
            // The raised panel's lip hangs below its rectangle and counts as part of the toast.
            float depth = p.PanelDepth(raised: true);
            float bottom = height - Math.Max(margin, ReservedBottom + ToastMetrics.Gap) - depth;
            float right = width - margin;

            ActionToastRects? drawnRects = null;
            NoticeToastRects? drawnNotice = null;
            foreach (var toast in drawList)
            {
                var lines = toast.Lines ??= toast is ActionToast action ? WrapAction(p, action) : Wrap(p, toast);
                if (IsMoving(toast)) UiBusy.Report(BusySource.Toast);
                if (!toast.Placed) continue;

                float x = right - lines.Width + toast.Slide;
                float y = bottom - toast.CurrentOffset - lines.Height;
                var box = new RectangleF(x, y, lines.Width, lines.Height);
                DrawToast(p, toast, lines, box);
                if (toast is NoticeToast notice) drawnNotice = DrawNotice(p, notice, box, depth);
                else if (toast is ActionToast actionToast) drawnRects = DrawAction(p, actionToast, box, depth);
            }
            ActionRects = drawnRects;
            NoticeRects = drawnNotice;

            SmallestTextSize = UiPainter.SmallestTextSize;
            renderer.ResetViewport();
        }

        /// <summary>
        /// Whether <paramref name="toast"/> is still taking its place: not yet given a slot, or sliding in or making room. The slide
        /// is an exponential approach that never reaches its target, so a move under <see cref="RestDistance"/> is at rest.
        /// </summary>
        public static bool IsMoving(NotificationToast toast) =>
            !toast.Placed || MathF.Abs(toast.Slide) > RestDistance || MathF.Abs(toast.CurrentOffset - toast.TargetOffset) > RestDistance;

        private static ToastLines Wrap(UiPainter p, NotificationToast toast) => new(
            ToastText.Wrap(toast.Title, ToastMetrics.TextWidth, line => p.Measure(line, ToastMetrics.TitleSize, FontFace.Text, FontWeight.SemiBold)),
            ToastText.Wrap(toast.Description, ToastMetrics.TextWidth, line => p.Measure(line, ToastMetrics.BodySize)));

        // An action toast grows to fit its text on one line each, so a long description widens the toast instead of wrapping.
        private static ToastLines WrapAction(UiPainter p, ActionToast toast)
        {
            float titleWidth = p.Measure(toast.Title, ToastMetrics.TitleSize, FontFace.Text, FontWeight.SemiBold);
            float bodyWidth = p.Measure(toast.Description, ToastMetrics.BodySize);
            float cluster = ClusterWidth(p, toast.ButtonLabel, toast.KeyHint);
            if (toast is NoticeToast notice) cluster += ToastMetrics.ActionClusterGap + ClusterWidth(p, notice.DismissLabel, notice.DismissKeyHint);
            float width = ToastMetrics.ActionWidth(titleWidth, bodyWidth, cluster);
            return new ToastLines(
                toast.Title.Length > 0 ? new[] { toast.Title } : Array.Empty<string>(),
                toast.Description.Length > 0 ? new[] { toast.Description } : Array.Empty<string>(),
                width);
        }

        // KeyHintWidth counts the gap before a label, which a key hint with no label does not have.
        private static float KeyCapWidth(UiPainter p, string keyHint) => p.KeyHintWidth(keyHint, "") - 10f;

        // A button and the key hint after it.
        private static float ClusterWidth(UiPainter p, string label, string keyHint) =>
            ToastMetrics.ActionClusterWidth(p.Measure(label, ActionLabelSize, FontFace.Text, FontWeight.Medium), KeyCapWidth(p, keyHint));

        /// <summary>
        /// Draws a button and its key hint so that they end at <paramref name="right"/>, over the card <paramref name="box"/>,
        /// and returns where the button is.
        /// </summary>
        private static RectangleF DrawButton(UiPainter p, string label, string keyHint, bool hovered, RectangleF box, float right, float depth)
        {
            float labelWidth = p.Measure(label, ActionLabelSize, FontFace.Text, FontWeight.Medium);
            float centreY = box.Y + box.Height / 2f;
            var button = new RectangleF(right - ClusterWidth(p, label, keyHint), centreY - ToastMetrics.ActionButtonHeight / 2f,
                ToastMetrics.ActionButtonWidth(labelWidth), ToastMetrics.ActionButtonHeight);
            p.Button(button, label);
            if (hovered) FocusLook.Hover(p, new FocusTarget(button, p.Skin.Shape.Radius, depth));
            p.KeyHint(button.Right + ToastMetrics.ActionKeyGap, centreY, keyHint, "");
            return button;
        }

        /// <summary>Draws the button and the key hint of <paramref name="toast"/> over its card and returns where they are.</summary>
        private static ActionToastRects DrawAction(UiPainter p, ActionToast toast, RectangleF box, float depth)
        {
            var button = DrawButton(p, toast.ButtonLabel, toast.KeyHint, toast.ButtonHovered, box, box.Right - ToastMetrics.PaddingRight, depth);
            return new ActionToastRects(new RectangleF(box.X, box.Y, box.Width, box.Height + depth), button);
        }

        // The button that dismisses stands at the right edge, the action's button before it.
        private static NoticeToastRects DrawNotice(UiPainter p, NoticeToast toast, RectangleF box, float depth)
        {
            var dismiss = DrawButton(p, toast.DismissLabel, toast.DismissKeyHint, toast.DismissHovered, box, box.Right - ToastMetrics.PaddingRight, depth);
            var button = DrawButton(p, toast.ButtonLabel, toast.KeyHint, toast.ButtonHovered, box, dismiss.X - ToastMetrics.ActionClusterGap, depth);
            return new NoticeToastRects(new RectangleF(box.X, box.Y, box.Width, box.Height + depth), button, dismiss);
        }

        /// <summary>Info takes the skin's accent; the other types take the colors the kit's result cards use for success and failure.</summary>
        private static Colour4 TypeColour(UiSkin skin, ToastType type) => type switch
        {
            ToastType.Success => skin.Judgements.Great,
            ToastType.Warning => skin.Colours.Danger,
            _ => skin.Colours.Accent
        };

        private static void DrawToast(UiPainter p, NotificationToast toast, ToastLines lines, RectangleF box)
        {
            var c = p.Skin.Colours;
            p.Panel(box, raised: true);
            p.Fill(new RectangleF(box.X + 10f, box.Y + 12f, 4f, box.Height - 24f), TypeColour(p.Skin, toast.Type), 2f);

            float textX = box.X + ToastMetrics.PaddingLeft;
            float y = box.Y + ToastMetrics.PaddingVertical;
            foreach (string line in lines.Title)
            {
                p.Text(line, textX, y, ToastMetrics.TitleSize, c.Text, FontFace.Text, FontWeight.SemiBold);
                y += ToastMetrics.TitleLineHeight;
            }
            if (lines.Title.Count > 0 && lines.Body.Count > 0) y += ToastMetrics.TitleBodyGap;
            foreach (string line in lines.Body)
            {
                p.Text(line, textX, y, ToastMetrics.BodySize, c.Muted);
                y += ToastMetrics.BodyLineHeight;
            }
        }
    }
}
