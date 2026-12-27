using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Notifications;

namespace OpenRT.UI.Kit
{
    /// <summary>The picture at the start of a field or in a heading's tile.</summary>
    internal enum FormIcon
    {
        None,
        Person,
        Lock,
        Tick
    }

    /// <summary>One of the two buttons of a form's row.</summary>
    /// <param name="Primary">In the accent colour: what the form is for.</param>
    /// <param name="Outside">It leads out of the game, which an arrow after the label says.</param>
    internal readonly record struct FormButton(string Label, bool Primary = false, bool Outside = false, bool Enabled = true);

    /// <summary>The lines a form's words were broken into, kept from one frame to the next. One per screen.</summary>
    internal sealed class FormLines
    {
        // Far more than the sentences a form can say in one language.
        private const int Kept = 64;
        private readonly Dictionary<(string Text, float Size, FontWeight Weight, float Width), IReadOnlyList<string>> lines = new();

        public IReadOnlyList<string> Of(UiPainter p, string text, float size, FontWeight weight, float width)
        {
            var key = (text, size, weight, width);
            if (lines.TryGetValue(key, out var found)) return found;
            if (lines.Count >= Kept) lines.Clear();
            return lines[key] = ToastText.Wrap(text, width, line => p.Measure(line, size, FontFace.Text, weight));
        }
    }

    /// <summary>
    /// A form on one raised panel: rows from the top, each with one part or several side by side. A row returns where its
    /// parts lie, for the pointer and the focus ring. A draw walks it twice with the same calls, first to learn its height
    /// for the panel and then to draw the parts, so it keeps nothing but the lines of its words between frames.
    /// </summary>
    internal ref struct FormCard
    {
        public const float Padding = 28f;
        private const float HeadingHeight = 52f, FieldHeight = 56f, ButtonHeight = 54f, LinkHeight = 30f;
        private const float IconRoom = 52f, ColumnGap = 12f, SwitchWidth = 44f;
        private const float MessageSize = 15f, DetailSize = 14f, NoteSize = 15f, MessageLine = 21f, NoteLine = 20f;

        // One string for each plain character, so that drawing a field letter by letter builds none.
        private static readonly string[] Letters = MakeLetters();

        private readonly UiPainter p;
        private readonly FormLines lines;
        private readonly float left, top, inner;
        private float y;

        /// <param name="draws">False walks the rows without drawing them, to learn <see cref="Height"/>.</param>
        public FormCard(UiPainter p, FormLines lines, float left, float top, float width, bool draws)
        {
            this.p = p;
            this.lines = lines;
            Draws = draws;
            this.left = left + Padding;
            this.top = top;
            inner = width - 2f * Padding;
            y = top + Padding;
        }

        public bool Draws { get; }

        /// <summary>How tall the panel is with the rows walked so far.</summary>
        public float Height => y + Padding - top;

        private Colour4 Accent => p.Skin.Colours.Accent;

        public void Space(float height) => y += height;

        /// <summary>A tile with its picture, the form's title and a quiet line below it.</summary>
        public void Heading(FormIcon icon, string title, string? subtitle)
        {
            var tile = new RectangleF(left, y, HeadingHeight, HeadingHeight);
            y += HeadingHeight;
            if (!Draws) return;
            var c = p.Skin.Colours;
            p.Fill(tile, c.AccentWash(p.PanelFace(raised: true).Fill, 0.28f, c.Text), 13f);
            Icon(icon, tile.X + tile.Width / 2f, tile.Y + tile.Height / 2f, 28f, c.Text);
            float x = tile.Right + 16f, room = left + inner - x;
            float cy = tile.Y + tile.Height / 2f;
            float middle = subtitle == null ? cy : cy - 11f;
            p.TextMiddle(p.Fit(title, room, 30f, FontFace.Display, FontWeight.Bold), x, middle, 30f, c.Text, FontFace.Display, FontWeight.Bold);
            // A name can be longer than any card.
            if (subtitle != null) p.TextMiddle(p.Fit(subtitle, room, 16f, role: UiTextRole.RowLabel), x, cy + 17f, 16f, c.Muted);
        }

        /// <summary>What the form says about itself, broken into as many lines as it needs, and the space under it.</summary>
        /// <param name="warning">Tinted as something that went wrong.</param>
        public void Message(string text, string? detail, bool warning)
        {
            const float padX = 16f, padY = 12f;
            float room = inner - 2f * padX;
            var head = lines.Of(p, text, MessageSize, FontWeight.Medium, room);
            var rest = detail == null ? null : lines.Of(p, detail, DetailSize, FontWeight.Regular, room);
            var box = new RectangleF(left, y, inner, 2f * padY + (head.Count + (rest?.Count ?? 0)) * MessageLine);
            y += box.Height + 14f;
            if (!Draws) return;
            var c = p.Skin.Colours;
            // A light tint, so that the quiet second line stays readable on it.
            var fill = warning ? UiPainter.Over(c.Danger.MultiplyAlpha(0.08f), c.Raised) : UiPainter.Over(c.Text.MultiplyAlpha(0.05f), c.Raised);
            var edge = warning ? UiPainter.Over(c.Danger.MultiplyAlpha(0.65f), c.Raised) : UiPainter.Over(c.Edge, c.Raised);
            p.Fill(box, edge, 12f);
            p.Fill(UiPainter.Inset(box, 1f), fill, 11f);
            float cy = box.Y + padY + MessageLine / 2f;
            foreach (string line in head)
            {
                p.TextMiddle(line, box.X + padX, cy, MessageSize, c.Text, FontFace.Text, FontWeight.Medium);
                cy += MessageLine;
            }
            if (rest == null) return;
            foreach (string line in rest)
            {
                p.TextMiddle(line, box.X + padX, cy, DetailSize, c.Muted);
                cy += MessageLine;
            }
        }

        /// <summary>
        /// A field of one line, sunk into the panel. A secret one is drawn as dots, or letter by letter when it is shown, so
        /// that no text the drawing keeps ever holds it whole. The accent edge says that typing goes here.
        /// </summary>
        /// <param name="text">What an open field holds; not read for a secret one.</param>
        /// <param name="secret">The characters of a secret field; null for an open one.</param>
        /// <param name="shown">Whether a secret field shows its characters.</param>
        /// <param name="reveal">The label of the button that shows or hides them; null for an open field.</param>
        /// <param name="revealRect">Where that button lies; empty without one.</param>
        public RectangleF Field(FormIcon icon, string placeholder, string text, LineEntry? secret, bool shown, string? reveal,
            bool focused, bool enabled, out RectangleF revealRect)
        {
            var row = new RectangleF(left, y, inner, FieldHeight);
            y += FieldHeight;
            float cy = row.Y + row.Height / 2f;
            revealRect = default;
            float right = row.Right - 16f;
            if (reveal != null)
            {
                float buttonWidth = Math.Max(70f, p.Measure(reveal, 15f, FontFace.Text, FontWeight.SemiBold) + 28f);
                revealRect = new RectangleF(row.Right - 10f - buttonWidth, cy - 18f, buttonWidth, 36f);
                right = revealRect.X - 12f;
            }
            if (!Draws) return row;

            var c = p.Skin.Colours;
            var well = UiPainter.Over(c.Background.MultiplyAlpha(0.6f), c.Surface);
            var edge = focused ? Accent : UiPainter.Over(c.Edge, well);
            float thick = focused ? 2f : 1f;
            p.Fill(row, edge, 12f);
            p.Fill(UiPainter.Inset(row, thick), well, 12f - thick);
            Icon(icon, row.X + 27f, cy, 22f, c.Muted);
            if (reveal != null)
            {
                p.Panel(revealRect);
                p.TextMiddle(reveal, revealRect.X + revealRect.Width / 2f, cy, 15f, enabled ? c.Text : c.Muted, FontFace.Text,
                    FontWeight.SemiBold, TextAlign.Centre);
            }

            float x = row.X + IconRoom;
            float room = Math.Max(0f, right - x - 4f);
            int length = secret?.Length ?? text.Length;
            var ink = enabled ? c.Text : c.Muted;
            float end = x;
            if (length == 0)
            {
                p.TextMiddle(placeholder, x + (focused ? 6f : 0f), cy, 18f, c.Muted);
            }
            else if (secret == null)
            {
                end += p.TextMiddle(p.FitStart(text, room, 18f), x, cy, 18f, ink);
            }
            else if (shown)
            {
                end += Spelled(secret, length, x, cy, room, ink);
            }
            else
            {
                const float step = 14f;
                int dots = Math.Min(length, (int)(room / step));
                for (int i = 0; i < dots; i++) p.Circle(x + 4f + i * step, cy, 4.5f, ink);
                end += dots * step;
            }
            if (focused) p.Fill(new RectangleF(end + 1f, cy - 11f, 2f, 22f), Accent);
            return row;
        }

        /// <summary>
        /// A switch at the left and a link at the right, as wide as each needs. Where both do not fit on one line, the link
        /// goes below the switch.
        /// </summary>
        public void SwitchAndLink(string label, bool on, bool switchEnabled, string link, bool linkEnabled,
            out RectangleF switchRect, out RectangleF linkRect)
        {
            float labelRoom = inner - SwitchWidth - ColumnGap;
            float labelWidth = Math.Min(labelRoom, p.Measure(label, 16f, FontFace.Text, FontWeight.Medium));
            float linkWidth = Math.Min(inner, p.Measure(link, 16f, FontFace.Text, FontWeight.Medium) + 25f);
            float switchWidth = SwitchWidth + ColumnGap + labelWidth;
            bool below = switchWidth + 2f * ColumnGap + linkWidth > inner;
            switchRect = new RectangleF(left, y, switchWidth, LinkHeight);
            linkRect = new RectangleF(below ? left : left + inner - linkWidth, below ? y + LinkHeight + 8f : y, linkWidth, LinkHeight);
            y = linkRect.Bottom;
            if (!Draws) return;

            var c = p.Skin.Colours;
            float cy = switchRect.Y + switchRect.Height / 2f;
            var track = new RectangleF(left, cy - 12f, SwitchWidth, 24f);
            p.Switch(track, on);
            // A switch that cannot be turned stands back.
            if (!switchEnabled) p.Fill(track, c.Raised.MultiplyAlpha(0.55f), 12f);
            p.TextMiddle(p.Fit(label, labelRoom, 16f, FontFace.Text, FontWeight.Medium), track.Right + ColumnGap, cy, 16f,
                switchEnabled ? c.Text : c.Muted, FontFace.Text, FontWeight.Medium);

            cy = linkRect.Y + linkRect.Height / 2f;
            var ink = linkEnabled ? c.Text : c.Muted;
            float width = p.TextMiddle(p.Fit(link, inner - 25f, 16f, FontFace.Text, FontWeight.Medium), linkRect.X, cy, 16f, ink,
                FontFace.Text, FontWeight.Medium);
            p.Fill(new RectangleF(linkRect.X, cy + 11f, width, 1f), UiPainter.Over(c.Muted.MultiplyAlpha(0.7f), c.Raised));
            p.OutsideIcon(linkRect.X + width + 17f, cy, 14f, c.Muted);
        }

        /// <summary>Two buttons of the same width side by side.</summary>
        public void Buttons(FormButton first, FormButton second, out RectangleF firstRect, out RectangleF secondRect)
        {
            float width = (inner - ColumnGap) / 2f;
            firstRect = new RectangleF(left, y, width, ButtonHeight);
            secondRect = new RectangleF(left + width + ColumnGap, y, width, ButtonHeight);
            y += ButtonHeight;
            if (!Draws) return;
            Button(firstRect, first);
            Button(secondRect, second);
        }

        /// <summary>Small quiet words, broken into as many lines as they need.</summary>
        public void Note(string text)
        {
            var broken = lines.Of(p, text, NoteSize, FontWeight.Regular, inner);
            float cy = y + NoteLine / 2f;
            y += broken.Count * NoteLine;
            if (!Draws) return;
            foreach (string line in broken)
            {
                p.TextMiddle(line, left, cy, NoteSize, p.Skin.Colours.Muted);
                cy += NoteLine;
            }
        }

        private void Button(RectangleF r, FormButton button)
        {
            var c = p.Skin.Colours;
            float arrow = button.Outside ? 26f : 0f;
            string label = p.Fit(button.Label, r.Width - 24f - arrow, 16f, FontFace.Text, FontWeight.SemiBold);
            // A button that takes nothing has no accent, whatever it is for.
            bool accent = button.Primary && button.Enabled;
            if (accent) p.ButtonFace(r);
            else p.Panel(r);
            float cy = r.Y + r.Height / 2f;
            float width = p.Measure(label, 16f, FontFace.Text, FontWeight.SemiBold);
            float x = r.X + (r.Width - width - arrow) / 2f;
            var ink = accent ? c.OnAccent : button.Enabled ? c.Text : c.Muted;
            p.TextMiddle(label, x, cy, 16f, ink, FontFace.Text, FontWeight.SemiBold);
            if (button.Outside) p.OutsideIcon(x + width + 18f, cy, 14f, accent ? c.OnAccent : c.Muted);
        }

        // The end of a secret that has room, drawn one character at a time; returns its width.
        private float Spelled(LineEntry secret, int length, float x, float cy, float room, Colour4 colour)
        {
            int first = length;
            float used = 0f;
            while (first > 0)
            {
                int start = first - 1;
                if (start > 0 && char.IsLowSurrogate(secret[start]) && char.IsHighSurrogate(secret[start - 1])) start--;
                float wide = p.Measure(LetterAt(secret, start, first), 18f);
                if (used + wide > room) break;
                used += wide;
                first = start;
            }
            float drawn = 0f;
            for (int i = first; i < length;)
            {
                int next = i + (i + 1 < length && char.IsHighSurrogate(secret[i]) && char.IsLowSurrogate(secret[i + 1]) ? 2 : 1);
                drawn += p.TextMiddle(LetterAt(secret, i, next), x + drawn, cy, 18f, colour);
                i = next;
            }
            return drawn;
        }

        private static string LetterAt(LineEntry entry, int start, int end)
        {
            char first = entry[start];
            if (end - start == 2) return new string(new[] { first, entry[start + 1] });
            // A line wiped while it is drawn gives nothing but zeros, which draw as a space.
            return first < Letters.Length ? Letters[first] : first.ToString();
        }

        private static string[] MakeLetters()
        {
            var letters = new string[128];
            for (int i = 0; i < letters.Length; i++) letters[i] = i < ' ' ? " " : ((char)i).ToString();
            return letters;
        }

        private void Icon(FormIcon icon, float cx, float cy, float size, Colour4 colour)
        {
            switch (icon)
            {
                case FormIcon.Person:
                    p.PersonIcon(cx, cy, size, colour);
                    break;
                case FormIcon.Lock:
                    p.LockIcon(cx, cy, size, colour);
                    break;
                case FormIcon.Tick:
                    float unit = size / 30f;
                    p.Capsule(new Vector2(cx - 10f * unit, cy), new Vector2(cx - 3f * unit, cy + 8f * unit), 3.6f * unit, colour);
                    p.Capsule(new Vector2(cx - 3f * unit, cy + 8f * unit), new Vector2(cx + 11f * unit, cy - 8f * unit), 3.6f * unit, colour);
                    break;
            }
        }
    }
}
