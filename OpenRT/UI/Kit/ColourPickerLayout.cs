using System;
using System.Numerics;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Where each part of a colour picker lies, measured from the top-left corner of its panel on the surface's canvas. The
    /// drawing and the pointer hit test both read these, so what is drawn is what can be pressed.
    /// </summary>
    public static class ColourPickerLayout
    {
        public const float Pad = 14f;
        public const float SquareHeight = 240f;
        public const float HueHeight = 18f;

        /// <summary>The handles' ring radius, and how much a hovered or dragged handle grows.</summary>
        public const float HandleRadius = 9f;
        public const float HandleGrowth = 2f;

        /// <summary>How many channel modes the mode list holds.</summary>
        public const int ModeCount = 3;

        private const float StripGap = 14f;
        private const float RowGap = 16f;
        private const float RowHeight = KitControls.NumberFieldHeight;
        private const float LabelHeight = 20f;
        private const float ModeWidth = 102f;
        private const float PairWidth = 60f;
        private const float RowGapX = 8f;
        private const float ChannelGap = 6f;

        // The hue strip's body is six equal segments between its two end caps, so the width less the strip's height must divide by
        // six for a segment's edge to land on the same coordinate as its neighbour's (here 42 units each).
        private const float ContentWidth = 270f;
        private const float HexWidth = ContentWidth - PairWidth - ModeWidth - 2f * RowGapX;
        private const float ChannelWidth = (ContentWidth - 2f * ChannelGap) / 3f;

        // The list is wider than the closed control, since its rows carry a check mark before the name, and shares the control's
        // right edge so the list stays over the panel. Its rows and padding are those of KitControls.DropdownOptionRect.
        private const float ModeListWidth = 124f;
        private const float ListPad = 8f;
        private const float ListGap = 8f;

        private const float SquareTop = Pad;
        private const float HueTop = SquareTop + SquareHeight + StripGap;
        private const float SwatchRowTop = HueTop + HueHeight + RowGap;
        private const float LabelTop = SwatchRowTop + RowHeight + 12f;
        private const float FieldRowTop = LabelTop + LabelHeight;

        /// <summary>The panel's width: the closed mode dropdown needs 102 units, and the rest of its row holds the swatch pair and the hex field.</summary>
        public const float Width = ContentWidth + 2f * Pad;

        /// <summary>The panel's height with no remark under a number field.</summary>
        public const float BaseHeight = FieldRowTop + RowHeight + Pad;

        /// <summary>How much taller the panel is while a number field's remark shows.</summary>
        public const float NoteHeight = KitControls.NoteHeight;

        public static float HeightOf(bool noted) => BaseHeight + (noted ? NoteHeight : 0f);

        public static RectangleF Panel(Vector2 origin, bool noted) => new(origin.X, origin.Y, Width, HeightOf(noted));

        /// <summary>The saturation (to the right) and brightness (upward) square.</summary>
        public static RectangleF Square(Vector2 origin) => new(origin.X + Pad, origin.Y + SquareTop, ContentWidth, SquareHeight);

        /// <summary>The hue strip; its two ends are half circles, so its handle travels between the centres of the end caps.</summary>
        public static RectangleF HueStrip(Vector2 origin) => new(origin.X + Pad, origin.Y + HueTop, ContentWidth, HueHeight);

        /// <summary>The old and new swatches, side by side.</summary>
        public static RectangleF Pair(Vector2 origin) => new(origin.X + Pad, origin.Y + SwatchRowTop, PairWidth, RowHeight);

        public static RectangleF Hex(Vector2 origin)
        {
            var pair = Pair(origin);
            return new RectangleF(pair.Right + RowGapX, pair.Y, HexWidth, RowHeight);
        }

        /// <summary>The closed mode dropdown.</summary>
        public static RectangleF Mode(Vector2 origin)
        {
            var hex = Hex(origin);
            return new RectangleF(hex.Right + RowGapX, hex.Y, ModeWidth, RowHeight);
        }

        /// <summary>The number field of channel <paramref name="index"/> (0 to 2).</summary>
        public static RectangleF Channel(Vector2 origin, int index) =>
            new(origin.X + Pad + index * (ChannelWidth + ChannelGap), origin.Y + FieldRowTop, ChannelWidth, RowHeight);

        /// <summary>
        /// The right edge of the remark chip under channel <paramref name="index"/>: the field's own right edge, moved inward just
        /// far enough that a chip <paramref name="chipWidth"/> wide stays between the panel's left and right padding. The red field
        /// sits at the left padding and the blue one at the right, so a wide chip would otherwise leave the panel.
        /// </summary>
        public static float NoteRight(Vector2 origin, int index, float chipWidth)
        {
            float innerLeft = origin.X + Pad;
            float innerRight = origin.X + Width - Pad;
            float right = Channel(origin, index).Right;
            // A chip wider than the whole inner area keeps its left edge on the padding.
            return Math.Max(Math.Min(right, innerRight), innerLeft + chipWidth);
        }

        /// <summary>The top of the channel labels, which sit above their number fields.</summary>
        public static float LabelTopOf(Vector2 origin) => origin.Y + LabelTop;

        /// <summary>
        /// The mode dropdown's open list: under the dropdown while its bottom edge, lip included, stays at or above
        /// <see cref="ColourPickerLimits.BottomLimit"/> (clear of the key hint strip), otherwise above it. The three rows always
        /// fit on one side, so the list never scrolls.
        /// </summary>
        public static RectangleF ModeList(Vector2 origin, ColourPickerLimits limits)
        {
            var mode = Mode(origin);
            float height = ModeCount * KitControls.DropdownItemHeight + ListPad * 2f;
            float below = mode.Bottom + limits.Lip + ListGap;
            bool fitsBelow = below + height + limits.Lip <= limits.BottomLimit;
            float y = fitsBelow ? below : mode.Y - ListGap - height - limits.Lip;
            return new RectangleF(mode.Right - ModeListWidth, y, ModeListWidth, height);
        }

        /// <summary>The row of the <paramref name="slot"/>-th mode in <paramref name="list"/>.</summary>
        public static RectangleF ModeOption(RectangleF list, int slot) => KitControls.DropdownOptionRect(list, slot);

        /// <summary>The square's handle for a colour of saturation <paramref name="saturation"/> and brightness <paramref name="brightness"/>, both in [0, 1].</summary>
        public static Vector2 SquareHandle(Vector2 origin, float saturation, float brightness)
        {
            var square = Square(origin);
            return new Vector2(square.X + square.Width * saturation, square.Y + square.Height * (1f - brightness));
        }

        /// <summary>The hue strip's handle for a hue of <paramref name="hue"/> degrees in [0, 360].</summary>
        public static Vector2 HueHandle(Vector2 origin, float hue)
        {
            var strip = HueStrip(origin);
            float cap = strip.Height / 2f;
            return new Vector2(strip.X + cap + (strip.Width - strip.Height) * hue / 360f, strip.Y + cap);
        }

        /// <summary>The saturation and brightness a pointer at <paramref name="point"/> asks for, clamped to the square.</summary>
        public static (float Saturation, float Brightness) SquareValueAt(Vector2 origin, Vector2 point)
        {
            var square = Square(origin);
            return (Math.Clamp((point.X - square.X) / square.Width, 0f, 1f), Math.Clamp(1f - (point.Y - square.Y) / square.Height, 0f, 1f));
        }

        /// <summary>The hue in degrees a pointer at <paramref name="point"/> asks for, clamped to the strip's ends.</summary>
        public static float HueAt(Vector2 origin, Vector2 point)
        {
            var strip = HueStrip(origin);
            float cap = strip.Height / 2f;
            return Math.Clamp((point.X - strip.X - cap) / (strip.Width - strip.Height), 0f, 1f) * 360f;
        }
    }
}
