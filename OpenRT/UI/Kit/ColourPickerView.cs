using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The colour picker popover as the kit draws it: a raised panel holding the saturation and brightness square, the hue strip,
    /// the old and new swatches with the hex field, and the mode dropdown over three number fields. Everything is positioned
    /// from the panel's top-left corner on the surface's canvas by <see cref="ColourPickerLayout"/>, and drawn from one
    /// <see cref="ColourPickerSnapshot"/>, so a frame formats and allocates nothing.
    /// </summary>
    internal static class ColourPickerView
    {
        private static readonly Colour4[] HueStops =
        {
            Colour4.FromHex("#FF0000"), Colour4.FromHex("#FFFF00"), Colour4.FromHex("#00FF00"), Colour4.FromHex("#00FFFF"),
            Colour4.FromHex("#0000FF"), Colour4.FromHex("#FF00FF"), Colour4.FromHex("#FF0000")
        };

        private static readonly Colour4 HandleShadow = new(0f, 0f, 0f, 0.35f);

        /// <summary>
        /// Draws the picker (draw thread, the surface's virtual viewport active). <paramref name="focusVisible"/> says whether the
        /// keyboard focus ring is shown, which marks only the part that has the focus.
        /// </summary>
        internal static void Draw(UiPainter p, ColourPickerSnapshot look, bool focusVisible)
        {
            var c = p.Skin.Colours;
            float radius = p.Skin.Shape.Radius;
            var origin = look.Origin;
            p.Panel(new RectangleF(origin.X, origin.Y, ColourPickerLayout.Width, look.Height), raised: true);

            // Saturation grows to the right and brightness upward. Two layers, as a stylesheet paints it: a single four-colour quad
            // is two triangles and shows a crease along their shared diagonal.
            var square = ColourPickerLayout.Square(origin);
            p.HorizontalGradient(square, Colour4.White, look.HueColour, radius);
            p.VerticalGradient(square, Colour4.Transparent, Colour4.Black, radius);
            p.Outline(square, radius, 1f, c.Muted.MultiplyAlpha(0.5f));
            // The rings of the square and the strip lie under their handles, which reach past the edge the ring hugs.
            if (focusVisible && look.Focus == ColourPickerPart.Square) FocusLook.Ring(p, new FocusTarget(square, radius));
            var squareHandle = ColourPickerLayout.SquareHandle(origin, look.Saturation, look.Brightness);
            DrawHandle(p, squareHandle, look.Colour, look.SquareHandleHovered);

            var strip = ColourPickerLayout.HueStrip(origin);
            DrawHueStrip(p, strip);
            if (focusVisible && look.Focus == ColourPickerPart.Hue) FocusLook.Ring(p, new FocusTarget(strip, strip.Height / 2f));
            DrawHandle(p, ColourPickerLayout.HueHandle(origin, look.Hue), look.HueColour, look.HueHandleHovered);

            DrawSwatchPair(p, ColourPickerLayout.Pair(origin), look.Original, look.Colour);
            var hex = ColourPickerLayout.Hex(origin);
            DrawHexField(p, hex, look);

            var mode = ColourPickerLayout.Mode(origin);
            KitControls.DrawDropdown(p, mode, look.ModeName, look.ModeListOpen);
            float labelTop = ColourPickerLayout.LabelTopOf(origin);
            for (int i = 0; i < 3; i++)
            {
                var field = ColourPickerLayout.Channel(origin, i);
                p.Text(look.Labels[i], field.X + field.Width / 2f, labelTop, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                KitControls.DrawNumberField(p, field, look.Values[i], look.Edits[i]);
            }

            if (look.Note != null)
            {
                var noted = ColourPickerLayout.Channel(origin, look.NoteField);
                float right = ColourPickerLayout.NoteRight(origin, look.NoteField, KitControls.FieldNoteWidth(p, look.Note));
                KitControls.DrawFieldNote(p, right, noted.Bottom + 4f, look.Note);
            }

            if (focusVisible) DrawFocus(p, look, hex, mode, radius);

            // The list is drawn last so it covers whatever lies under it, as an open dropdown's list does everywhere else.
            if (look.ModeListOpen)
            {
                var geometry = new KitControls.DropdownGeometry(look.ModeListRect, 0, ColourPickerLayout.ModeCount);
                KitControls.DrawDropdownList(p, geometry, ColourPicker.ModeNames, (int)look.Mode, look.ModeHighlight);
            }
        }

        // The rings of the hex field, the mode dropdown and the number fields; Draw puts the square's and the strip's under their handles.
        private static void DrawFocus(UiPainter p, ColourPickerSnapshot look, RectangleF hex, RectangleF mode, float radius)
        {
            float depth = p.PanelDepth(raised: true);
            switch (look.Focus)
            {
                case ColourPickerPart.Square:
                case ColourPickerPart.Hue:
                    break;
                case ColourPickerPart.Hex:
                    FocusLook.Ring(p, new FocusTarget(hex, radius, depth));
                    break;
                case ColourPickerPart.Mode:
                    FocusLook.Ring(p, new FocusTarget(mode, radius, depth));
                    break;
                default:
                    int field = look.Focus - ColourPickerPart.Field1;
                    FocusLook.Ring(p, new FocusTarget(ColourPickerLayout.Channel(look.Origin, field), radius, depth));
                    break;
            }
        }

        // A hex field being typed in looks like a number field being typed in: an accent outline, the selected text on a wash, a
        // caret after text that was typed, and the colour's own text faintly while the draft is empty.
        private static void DrawHexField(UiPainter p, RectangleF hex, ColourPickerSnapshot look)
        {
            var c = p.Skin.Colours;
            float centreX = hex.X + hex.Width / 2f;
            float centreY = hex.Y + hex.Height / 2f;
            p.Panel(hex, raised: true);
            if (!look.HexEditing)
            {
                p.TextMiddle(look.Hex, centreX, centreY, 16f, c.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Centre);
                return;
            }

            p.Outline(hex, p.Skin.Shape.Radius, 2f, c.Accent);
            float width = p.Measure(look.Hex, 16f, FontFace.Mono, FontWeight.Medium);
            if (look.HexSelected)
            {
                p.Fill(new RectangleF(centreX - width / 2f - 6f, centreY - 13f, width + 12f, 26f), c.AccentWash(p.PanelFace(raised: true).Fill, 0.32f, c.Text), 5f);
                p.TextMiddle(look.Hex, centreX, centreY, 16f, c.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Centre);
                return;
            }

            float left = centreX - (width + 3f) / 2f;
            p.TextMiddle(look.Hex, left, centreY, 16f, look.HexDraftEmpty ? c.Faint : c.Text, FontFace.Mono, FontWeight.Medium);
            p.Fill(new RectangleF(left + width + 2f, centreY - 10f, 2f, 20f), c.Accent);
        }

        // The ring reads on any colour: white against dark ones, the dark outer ring against light ones. A hovered handle grows,
        // as the music player's seek knob does, by as much as the panel's padding leaves room for at the square's edge.
        private static void DrawHandle(UiPainter p, Vector2 centre, Colour4 fill, bool hovered)
        {
            float grow = hovered ? ColourPickerLayout.HandleGrowth : 0f;
            float radius = ColourPickerLayout.HandleRadius;
            p.Circle(centre.X, centre.Y, radius - 0.75f + grow, fill);
            p.Arc(centre.X, centre.Y, radius + grow, 3f, 0f, 360f, Colour4.White);
            p.Arc(centre.X, centre.Y, radius + 2.25f + grow, 1.5f, 0f, 360f, HandleShadow);
        }

        // A gradient quad rounds all four of its corners, so the strip's body is square and its two ends are solid circles in the
        // first and last stop's colour, which continue the body without a seam.
        private static void DrawHueStrip(UiPainter p, RectangleF strip)
        {
            float cap = strip.Height / 2f;
            float segment = (strip.Width - strip.Height) / (HueStops.Length - 1);
            p.Circle(strip.X + cap, strip.Y + cap, cap, HueStops[0]);
            p.Circle(strip.Right - cap, strip.Y + cap, cap, HueStops[^1]);
            for (int i = 0; i < HueStops.Length - 1; i++)
                p.HorizontalGradient(new RectangleF(strip.X + cap + i * segment, strip.Y, segment, strip.Height), HueStops[i], HueStops[i + 1]);
            p.Outline(strip, cap, 1f, p.Skin.Colours.Muted.MultiplyAlpha(0.5f));
        }

        // Each half is a whole swatch drawn under a scissor, so the two halves meet on a straight line while the pair keeps the
        // rounded outer corners and the edge of a single swatch.
        private static void DrawSwatchPair(UiPainter p, RectangleF pair, Colour4 original, Colour4 current)
        {
            float half = pair.Width / 2f;
            // The scissor reaches below the pair so a keycap skin's lip under the swatch is not cut off.
            var oldHalf = new RectangleF(pair.X - 2f, pair.Y - 2f, half + 2f, pair.Height + 12f);
            var newHalf = new RectangleF(pair.X + half, pair.Y - 2f, half + 2f, pair.Height + 12f);
            p.Renderer.PushScissor(oldHalf);
            KitControls.DrawSwatch(p, pair, original);
            p.Renderer.PopScissor();
            p.Renderer.PushScissor(newHalf);
            KitControls.DrawSwatch(p, pair, current);
            p.Renderer.PopScissor();
        }
    }
}
