using System.Collections.Generic;
using System.Numerics;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// A control the focus ring and the hover wash can mark, in canvas units. <paramref name="Rect"/> is the control's
    /// face, <paramref name="Radius"/> its corner radius, and <paramref name="Depth"/> how far the skin's keycap lip hangs
    /// below the face, so the ring wraps the whole key. <paramref name="Clip"/> is where a scrolling list shows its rows, or
    /// null for a control that never scrolls: the looks of a row scrolled half out of view stop at the list's edge.
    /// </summary>
    public readonly record struct FocusTarget(RectangleF Rect, float Radius, float Depth = 0f, RectangleF? Clip = null);

    /// <summary>
    /// The two looks every screen shares. The ring is an accent line <see cref="RingWidth"/> wide, <see cref="RingGap"/> outside
    /// the control, with the gap filled in the panel color and an edge line of the panel color outside the accent line: the
    /// cushion keeps the line apart from an accent-filled neighbor (the selected song row, a primary button, the active
    /// tab), where an accent line on its own would read as a thicker edge. Hover is a faint wash of the text color, which
    /// darkens a light surface and lightens a dark one, so it works on every fill and does not compete with the accent wash
    /// that marks a selection.
    /// </summary>
    public static class FocusLook
    {
        public const float RingWidth = 3.5f;
        public const float RingGap = 3f;
        public const float RingEdge = 2f;
        public const float HoverWash = 0.10f;

        /// <summary>Draws the focus ring around <paramref name="target"/> (draw thread, virtual viewport active).</summary>
        public static void Ring(UiPainter p, FocusTarget target)
        {
            if (target.Clip is { } clip) p.Renderer.PushScissor(clip);
            var card = new RectangleF(target.Rect.X, target.Rect.Y, target.Rect.Width, target.Rect.Height + target.Depth);
            var (cushion, _) = p.PanelFace();
            float inner = RingGap, middle = RingGap + RingWidth, outer = RingGap + RingWidth + RingEdge;
            p.Outline(UiPainter.Inset(card, -inner), target.Radius + inner, RingGap, cushion);
            p.Outline(UiPainter.Inset(card, -middle), target.Radius + middle, RingWidth, p.Skin.Colours.Accent);
            p.Outline(UiPainter.Inset(card, -outer), target.Radius + outer, RingEdge, cushion);
            if (target.Clip != null) p.Renderer.PopScissor();
        }

        /// <summary>Draws the hover wash over <paramref name="target"/> at its own corner radius, with no outline.</summary>
        public static void Hover(UiPainter p, FocusTarget target)
        {
            if (target.Clip is { } clip) p.Renderer.PushScissor(clip);
            p.Fill(target.Rect, p.Skin.Colours.Text.MultiplyAlpha(HoverWash), target.Radius);
            if (target.Clip != null) p.Renderer.PopScissor();
        }
    }

    /// <summary>
    /// The controls of one drawn frame: the ones the focus ring can mark, by the screen's own key for them, and the ones the
    /// hover wash can mark, in drawing order. A screen builds it from the hit rectangles its drawing recorded, then paints
    /// the ring and the hover over the frame, so the looks cost the row drawing nothing.
    /// </summary>
    public sealed class LookTargets
    {
        private readonly Dictionary<string, FocusTarget> focus = new();
        private readonly List<FocusTarget> hover = new();

        /// <summary>The number of controls the ring can mark.</summary>
        public int FocusCount => focus.Count;

        /// <summary>The number of controls the hover wash can mark.</summary>
        public int HoverCount => hover.Count;

        /// <summary>Offers a control to the ring under <paramref name="key"/>; the first offer for a key stands.</summary>
        public void AddFocus(string key, FocusTarget target) => focus.TryAdd(key, target);

        /// <summary>Offers a control to the hover wash; a control added later lies above an earlier one.</summary>
        public void AddHover(FocusTarget target) => hover.Add(target);

        /// <summary>The control the ring marks for <paramref name="key"/>, or null when the frame has none (it is scrolled out of view).</summary>
        public FocusTarget? FocusOf(string? key) => key != null && focus.TryGetValue(key, out var target) ? target : null;

        /// <summary>The topmost hover control under <paramref name="canvasPoint"/>, or null.</summary>
        public FocusTarget? HoverAt(Vector2 canvasPoint)
        {
            for (int i = hover.Count - 1; i >= 0; i--)
            {
                if (hover[i].Rect.Contains(canvasPoint)) return hover[i];
            }
            return null;
        }

        /// <summary>
        /// Draws the hover wash under <paramref name="pointer"/> (when it is over a control), then the ring on the control
        /// <paramref name="focusKey"/> names when <paramref name="ringVisible"/>.
        /// </summary>
        public void Paint(UiPainter p, string? focusKey, bool ringVisible, Vector2? pointer)
        {
            if (pointer is { } point && HoverAt(point) is { } over) FocusLook.Hover(p, over);
            if (ringVisible && FocusOf(focusKey) is { } marked) FocusLook.Ring(p, marked);
        }
    }
}
