using System;
using System.Collections.Generic;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    public sealed partial class GetMapsView
    {
        private const float DetailLevel = 28f;
        private const float FactRow = 21f;

        private void DrawResults(UiPainter p, GetMapsViewModel m, double preview)
        {
            var area = ResultsArea(m);
            var c = p.Skin.Colours;
            switch (m.Page)
            {
                case GetMapsPage.NothingFound:
                    DrawEmpty(p, area, Texts.Common.SearchNoResults(), Texts.GetMaps.NothingFoundHint(), Texts.GetMaps.ClearEverything(),
                        GetMapsButton.ClearEverything);
                    return;
                case GetMapsPage.AllOwned:
                    DrawEmpty(p, area, Texts.GetMaps.AllOwnedHeading(), Texts.GetMaps.AllOwnedHint(), Texts.GetMaps.ShowOwned(),
                        GetMapsButton.ShowOwned);
                    return;
                case GetMapsPage.OwnedSoFar:
                    DrawEmpty(p, area, Texts.GetMaps.OwnedSoFarHeading(), Texts.GetMaps.OwnedSoFarHint(), Texts.GetMaps.LookFurther(),
                        GetMapsButton.LookFurther);
                    return;
            }

            if (m.Page == GetMapsPage.CloseMatches)
            {
                float y = area.Y - CloseRoom - (m.Grid ? 0f : ColumnRoom);
                if (m.NothingFor is { } nothing)
                    Line(p, nothing.Value, area.Width, area.X + 2f, y + 14f, 15f, c.Muted);
                p.TextMiddle(Texts.GetMaps.CloseMatchesHeading(), area.X + 2f, y + 39f, 20f, c.Text, FontFace.Display, FontWeight.Bold);
            }
            if (!m.Grid) DrawColumns(p, m, area);

            Add(GetMapsHitKind.ResultsArea, -1, area);
            // Room for the outline of the marked map, which lies on the edge of the area.
            p.Renderer.PushScissor(new RectangleF(area.X - 4f, area.Y, area.Width + 8f, area.Height));
            if (m.Page == GetMapsPage.Loading)
            {
                for (int i = 0; i < (m.Grid ? LoadingCards : (int)(area.Height / ListPitch)); i++)
                    DrawPlaceholder(p, CardRect(i, area, 0f, m.Grid), m.Grid);
            }
            else
            {
                var (first, count) = Visible(m.Scroll, m.Cards.Count, m.Grid, area.Height);
                for (int i = first; i < first + count; i++)
                {
                    var rect = CardRect(i, area, m.Scroll, m.Grid);
                    // A scroll or a new search brings many lines at once, so they are drawn off the draw thread and appear over
                    // the next frames, the top of the list first. The marked map's may take a little of this frame.
                    bool marked = m.Cards[i].Number == m.Current?.Number;
                    using (p.WithTextPriority(marked ? TextPriority.Budgeted : TextPriority.Deferred, first - i))
                    {
                        if (m.Grid) DrawCard(p, m, m.Cards[i], i, rect, area, preview);
                        else DrawRow(p, m, m.Cards[i], i, rect, area, preview);
                    }
                }
                if (m.LoadingMore)
                {
                    // Placeholders stand where the next maps will, from the start of a row of their own.
                    int start = (m.Cards.Count + Columns(m.Grid) - 1) / Columns(m.Grid) * Columns(m.Grid);
                    for (int i = start; i < start + (m.Grid ? MoreCards : MoreRows); i++)
                    {
                        var rect = CardRect(i, area, m.Scroll, m.Grid);
                        if (rect.Y < area.Bottom) DrawPlaceholder(p, rect, m.Grid);
                    }
                }
            }
            p.Renderer.PopScissor();
            if (m.Page != GetMapsPage.Loading)
            {
                int rows = RowsOf(m.Cards.Count, m.Grid) + (m.LoadingMore ? RowsOf(m.Grid ? MoreCards : MoreRows, m.Grid) : 0);
                Scrollbar(p, new RectangleF(area.Right + 6f, area.Y, 4f, area.Height), m.Scroll, rows * Pitch(m.Grid) + ListPad);
            }
        }

        private void DrawEmpty(UiPainter p, RectangleF area, string heading, string hint, string action, GetMapsButton button)
        {
            var c = p.Skin.Colours;
            float cx = area.X + area.Width / 2f, cy = area.Y + area.Height / 2f - 40f;
            p.TextMiddle(heading, cx, cy - 30f, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
            p.TextMiddle(hint, cx, cy + 6f, 16f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
            float width = p.Measure(action, 16f, FontFace.Text, FontWeight.SemiBold) + 56f;
            var rect = new RectangleF(cx - width / 2f, cy + 34f, width, 44f);
            p.Button(rect, action, primary: true);
            Add(GetMapsHitKind.Button, (int)button, rect);
        }

        // A part of a map is only clickable where the list shows it.
        private void AddClipped(GetMapsHitKind kind, int index, RectangleF rect, RectangleF area)
        {
            float top = Math.Max(rect.Y, area.Y), bottom = Math.Min(rect.Bottom, area.Bottom);
            if (bottom > top) Add(kind, index, new RectangleF(rect.X, top, rect.Width, bottom - top));
        }

        private static void DrawPlaceholder(UiPainter p, RectangleF r, bool grid)
        {
            if (!grid)
            {
                p.Skeleton(new RectangleF(r.X + 10f, r.Y + 21f, 24f, 24f));
                p.Skeleton(new RectangleF(r.X + 52f, r.Y + 9f, 76f, 48f));
                p.Skeleton(new RectangleF(r.X + 140f, r.Y + 14f, 260f, 16f));
                p.Skeleton(new RectangleF(r.X + 140f, r.Y + 40f, 160f, 13f));
                p.Skeleton(new RectangleF(r.X + 452f, r.Y + 25f, 420f, 16f));
                p.Skeleton(new RectangleF(r.Right - 166f, r.Y + 14f, 156f, 38f));
                return;
            }
            p.Panel(r, raised: true);
            p.Skeleton(new RectangleF(r.X + 1f, r.Y + 1f, r.Width - 2f, CoverHeight), 11f);
            p.Skeleton(new RectangleF(r.X + 12f, r.Y + 150f, r.Width * 0.7f, 18f));
            p.Skeleton(new RectangleF(r.X + 12f, r.Y + 176f, r.Width * 0.45f, 14f));
            p.Skeleton(new RectangleF(r.X + 12f, r.Y + 196f, r.Width * 0.85f, 14f));
            p.Skeleton(new RectangleF(r.X + 12f, r.Y + 218f, r.Width * 0.55f, 22f));
            p.Skeleton(new RectangleF(r.X + 12f, r.Y + 250f, r.Width - 24f, 36f));
        }

        private static void Cover(UiPainter p, GetMapsViewModel m, RectangleF r, string? hash, uint seed, float radius)
        {
            string? path = null;
            bool pending = hash != null && m.Covers.TryGetValue(hash, out path) && path == null;
            p.SongArt(r, path, pending, seed, radius);
        }

        private void DrawCard(UiPainter p, GetMapsViewModel m, MapCard card, int index, RectangleF r, RectangleF area, double preview)
        {
            var c = p.Skin.Colours;
            bool current = m.Current?.Number == card.Number;
            bool chosen = m.Chosen.Contains(card.Number);
            bool under = m.Hover is { } at && r.Contains(at) && area.Contains(at);
            AddClipped(GetMapsHitKind.Card, index, r, area);

            p.Panel(r, raised: true);
            if (chosen) p.Fill(UiPainter.Inset(r, 1f), c.AccentWash(c.Raised, 0.16f, c.Muted), p.Skin.Shape.Radius);
            if (current) p.Outline(r, p.Skin.Shape.Radius, 2f, c.Accent);

            var cover = new RectangleF(r.X + 1f, r.Y + 1f, r.Width - 2f, CoverHeight);
            Cover(p, m, cover, card.Cover, card.Seed, p.Skin.Shape.Radius);

            if (m.Owned.Contains(card.Number))
            {
                float width = p.Measure(Texts.GetMaps.MapOwned(), 14f, FontFace.Text, FontWeight.SemiBold) + 42f;
                var tag = new RectangleF(cover.Right - 8f - width, cover.Y + 8f, width, 25f);
                p.Fill(tag, new Colour4(0f, 0f, 0f, 0.74f), 12.5f);
                Tick(p, tag.X + 16f, tag.Y + 13f, Colour4.White);
                using (UiPainter.Audit?.Enter(UiTextRecorder.ScopeKind.OverImage) ?? default)
                    p.TextMiddle(Texts.GetMaps.MapOwned(), tag.X + 30f, tag.Y + 13f, 14f, Colour4.White, FontFace.Text, FontWeight.SemiBold);
            }
            else if (m.JobOf(card.Number) is null or { Refused: true } && (under || chosen || m.Chosen.Count > 0))
            {
                var pick = new RectangleF(cover.X + 8f, cover.Y + 8f, 30f, 30f);
                p.Fill(pick, chosen ? c.Accent : new Colour4(0f, 0f, 0f, 0.45f), 8f);
                p.Outline(pick, 8f, 2f, Colour4.White);
                if (chosen) Tick(p, pick.X + 15f, pick.Y + 15f, c.OnAccent);
                AddClipped(GetMapsHitKind.Pick, index, pick, area);
            }

            var play = new RectangleF(cover.Right - 50f, cover.Bottom - 52f, 42f, 42f);
            PreviewButton(p, m, card, play, preview, cover);
            AddClipped(GetMapsHitKind.CardPreview, index, play, area);

            float x = r.X + 12f, right = r.Right - 12f;
            float mark = card.Explicit ? 25f : 0f;
            float used = Line(p, card.Title, right - x - mark, x, r.Y + 156f, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
            if (card.Explicit && used > 0f) ExplicitSquare(p, x + used + 6f, r.Y + 156f);

            // The label is as wide as its text and the artist has the room beside it, so both wait for that text.
            if (!m.ManyModes)
            {
                Line(p, card.Artist, right - x, x, r.Y + 178f, 15f, c.Muted);
            }
            else if (p.FittedGlyph(card.ModesLine.Value, 110f, 14f) is { } modes)
            {
                float width = modes.Width + 12f;
                var label = new RectangleF(right - width, r.Y + 168f, width, 20f);
                p.Outline(label, 6f, 1f, c.Muted);
                p.DrawGlyph(modes, label.X + 6f, label.Y + 10f, UiPainter.TextAnchor.CapitalsMiddle, c.Muted);
                Line(p, card.Artist, right - x - width - 8f, x, r.Y + 178f, 15f, c.Muted);
            }

            // The mapper has the room the facts leave, so it waits for them.
            float meta = Ready(p, card.Meta.Value, right, r.Y + 200f, 14f, c.Muted, FontFace.Mono, FontWeight.Regular, TextAlign.Right);
            if (meta > 0f) Line(p, card.Mapped.Value, right - x - meta - 10f, x, r.Y + 200f, 14f, c.Muted);

            Chips(p, m, card, x, r.Y + 214f, right - x, 5);
            CardAction(p, m, card, index, new RectangleF(x, r.Y + 248f, right - x, 38f), area);
        }

        private void DrawColumns(UiPainter p, GetMapsViewModel m, RectangleF area)
        {
            var c = p.Skin.Colours;
            float y = area.Y - ColumnRoom / 2f;
            p.TextMiddle(Texts.Common.SongHeading(), area.X + 140f, y, 14f, c.Muted);
            p.TextMiddle(Texts.GetMaps.MapperColumn(), area.X + 452f, y, 14f, c.Muted);
            if (m.ManyModes) p.TextMiddle(Texts.GetMaps.ModeColumn(), area.X + 612f, y, 14f, c.Muted);
            p.TextMiddle(Texts.Common.ChartDifficulty(), area.X + (m.ManyModes ? 732f : 620f), y, 14f, c.Muted);
            p.TextMiddle(Texts.Common.SongLength(), area.X + 962f, y, 14f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
            p.TextMiddle(Texts.GetMaps.SizeColumn(), area.X + 1040f, y, 14f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
            p.Divider(area.X, area.Y - 2f, area.Width);
        }

        private void DrawRow(UiPainter p, GetMapsViewModel m, MapCard card, int index, RectangleF r, RectangleF area, double preview)
        {
            var c = p.Skin.Colours;
            bool current = m.Current?.Number == card.Number;
            bool chosen = m.Chosen.Contains(card.Number);
            bool under = m.Hover is { } at && r.Contains(at) && area.Contains(at);
            AddClipped(GetMapsHitKind.Card, index, r, area);

            if (current) p.Panel(r, raised: true);
            if (chosen || under) p.Fill(r, c.AccentWash(current ? c.Raised : c.Surface, chosen ? 0.16f : 0.08f, c.Muted), 10f);
            if (current) p.Outline(r, p.Skin.Shape.Radius, 1f, c.Accent);
            float cy = r.Y + r.Height / 2f;

            if (m.Owned.Contains(card.Number))
            {
                Tick(p, r.X + 25f, cy, c.Accent);
            }
            else if (m.JobOf(card.Number) is null or { Refused: true })
            {
                var pick = new RectangleF(r.X + 10f, cy - 15f, 30f, 30f);
                if (chosen)
                {
                    p.Fill(pick, c.Accent, 8f);
                    Tick(p, pick.X + 15f, cy, c.OnAccent);
                }
                else
                {
                    p.Outline(pick, 8f, 2f, c.Muted);
                }
                AddClipped(GetMapsHitKind.Pick, index, pick, area);
            }

            var thumb = new RectangleF(r.X + 52f, r.Y + 9f, 76f, 48f);
            Cover(p, m, thumb, card.Cover, card.Seed, 8f);
            var play = new RectangleF(thumb.X + 21f, thumb.Y + 7f, 34f, 34f);
            if (under || current || m.Preview == card.Number) PreviewButton(p, m, card, play, preview, thumb);
            AddClipped(GetMapsHitKind.CardPreview, index, play, area);

            float title = r.X + 140f, room = 296f;
            float mark = card.Explicit ? 25f : 0f;
            float used = Line(p, card.Title, room - mark, title, r.Y + 22f, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
            if (card.Explicit && used > 0f) ExplicitSquare(p, title + used + 6f, r.Y + 22f);
            Line(p, card.Artist, room, title, r.Y + 46f, 15f, c.Muted);
            Line(p, card.Mapper, m.ManyModes ? 148f : 156f, r.X + 452f, cy, 15f, c.Muted);
            if (m.ManyModes) Line(p, card.ModesLine.Value, 110f, r.X + 612f, cy, 14f, c.Muted);
            float chips = r.X + (m.ManyModes ? 732f : 620f);
            Chips(p, m, card, chips, cy - 12f, r.X + 900f - chips, 3);
            Ready(p, card.Length, r.X + 962f, cy, 15f, c.Text, FontFace.Mono, FontWeight.Regular, TextAlign.Right);
            Ready(p, card.Size.Value, r.X + 1040f, cy, 15f, c.Text, FontFace.Mono, FontWeight.Regular, TextAlign.Right);
            CardAction(p, m, card, index, new RectangleF(r.Right - 166f, cy - 19f, 156f, 38f), area);
        }

        private static void PreviewButton(UiPainter p, GetMapsViewModel m, MapCard card, RectangleF r, double preview, RectangleF cover)
        {
            var c = p.Skin.Colours;
            bool on = m.Preview == card.Number;
            bool under = m.Hover is { } at && r.Contains(at);
            float radius = r.Width / 2f, cx = r.X + radius, cy = r.Y + radius;
            var colour = on || under ? c.OnAccent : Colour4.White;
            p.Circle(cx, cy, radius, Colour4.White);
            p.Circle(cx, cy, radius - 2f, on || under ? c.Accent : new Colour4(0f, 0f, 0f, 0.68f));
            if (on) p.PauseIcon(cx, cy, radius * 0.85f, colour);
            else p.PlayIcon(cx, cy, radius * 0.85f, colour);
            if (!on) return;
            var bar = new RectangleF(cover.X, cover.Bottom - 5f, cover.Width, 5f);
            p.Fill(bar, new Colour4(0f, 0f, 0f, 0.55f));
            p.Fill(new RectangleF(bar.X, bar.Y, bar.Width * (float)Math.Clamp(preview, 0.0, 1.0), bar.Height), c.Accent);
        }

        private static void ExplicitSquare(UiPainter p, float x, float cy)
        {
            var c = p.Skin.Colours;
            p.Fill(new RectangleF(x, cy - 10f, 19f, 19f), c.Muted, 4f);
            p.TextMiddle(Texts.GetMaps.ExplicitMark(), x + 9.5f, cy, 14f, c.Surface, FontFace.Text, FontWeight.Bold, TextAlign.Centre);
        }

        /// <summary>The fill of a difficulty's chip: its band, thinned so that the skin's own text stays readable on it.</summary>
        private static Colour4 ChipFill(UiPainter p, double? rating)
        {
            var c = p.Skin.Colours;
            var band = rating is double value ? UiSkin.RhythmRatingColour(value) : c.Muted;
            // The highest band is nearly white, which would leave a light card without a chip.
            if (UiColourMath.ContrastRatio(band, c.Raised) < 1.5f) band = Colour4.Lerp(band, c.Text, 0.55f);
            return UiPainter.Over(band.MultiplyAlpha(0.24f), c.Raised);
        }

        private static TextGlyph? RatingOf(UiPainter p, MapChip chip) => p.GlyphOf(chip.Rating, 14f, FontFace.Mono, FontWeight.SemiBold);

        // While its number is not ready a chip is not drawn and takes the room of one such as 12.3.
        private static float ChipWidth(TextGlyph? rating) => rating == null ? 48f : Math.Max(34f, rating.Width + 14f);

        private static float Chip(UiPainter p, MapChip chip, TextGlyph? rating, float x, float y)
        {
            float width = ChipWidth(rating);
            if (rating == null) return width;
            p.Fill(new RectangleF(x, y, width, 24f), ChipFill(p, chip.Value), 12f);
            p.DrawGlyph(rating, x + width / 2f, y + 12f, UiPainter.TextAnchor.CapitalsMiddle, p.Skin.Colours.Text, TextAlign.Centre);
            return width;
        }

        // The difficulties of the chosen mode, or all of them, with a line between those of two modes.
        private void Chips(UiPainter p, GetMapsViewModel m, MapCard card, float x, float y, float room, int most)
        {
            var c = p.Skin.Colours;
            int total = 0;
            for (int s = 0; s < card.Sets.Count; s++)
            {
                if (m.Mode == null || card.Sets[s].Mode == m.Mode) total += card.Sets[s].Total;
            }
            int show = total > most ? most - 1 : total;
            float at = x;
            int drawn = 0;
            for (int s = 0; s < card.Sets.Count && drawn < show; s++)
            {
                var set = card.Sets[s];
                if (m.Mode != null && set.Mode != m.Mode) continue;
                for (int i = 0; i < set.Chips.Count && drawn < show; i++)
                {
                    if (i == 0 && drawn > 0)
                    {
                        p.Fill(new RectangleF(at + 1f, y + 3f, 1f, 18f), c.Muted);
                        at += 8f;
                    }
                    // Room is kept for the number of those left out.
                    if (at + 52f > x + room - (total > drawn + 1 ? 30f : 0f)) goto counted;
                    at += Chip(p, set.Chips[i], RatingOf(p, set.Chips[i]), at, y) + 5f;
                    drawn++;
                }
            }
        counted:
            if (total > drawn) Ready(p, Hidden(total - drawn), at + 2f, y + 12f, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
        }

        private void CardAction(UiPainter p, GetMapsViewModel m, MapCard card, int index, RectangleF r, RectangleF area)
        {
            var (action, cancel) = ActionButton(p, m, card, r, size: false);
            AddClipped(GetMapsHitKind.CardAction, index, action, area);
            if (cancel.Width > 0f) AddClipped(GetMapsHitKind.CardCancel, index, cancel, area);
        }

        // Download, Play, the progress of a download with its cancel button, or Try again. Returns what can be pressed; the
        // second rectangle is empty without a cancel button.
        private static (RectangleF Action, RectangleF Cancel) ActionButton(UiPainter p, GetMapsViewModel m, MapCard card, RectangleF r, bool size)
        {
            var c = p.Skin.Colours;
            float cy = r.Y + r.Height / 2f;
            if (m.Owned.Contains(card.Number))
            {
                if (p.Skin.Shape.Style == SurfaceStyle.Keycap)
                    p.Fill(new RectangleF(r.X, r.Y + 4f, r.Width, r.Height), UiPainter.Over(new Colour4(0f, 0f, 0f, 0.25f), c.Accent), p.Skin.Shape.Radius);
                p.Fill(r, c.Accent, p.Skin.Shape.Radius);
                float width = p.Measure(Texts.Common.PlaySong(), 16f, FontFace.Text, FontWeight.SemiBold);
                float left = r.X + (r.Width - width - 24f) / 2f;
                p.PlayIcon(left + 8f, cy, 17f, c.OnAccent);
                p.TextMiddle(Texts.Common.PlaySong(), left + 24f, cy, 16f, c.OnAccent, FontFace.Text, FontWeight.SemiBold);
                return (r, default);
            }
            var job = m.JobOf(card.Number);
            if (job == null || job.Finished)
            {
                p.Panel(r, raised: true);
                string label = Texts.GetMaps.DownloadMap();
                float width = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold);
                var sized = size ? p.GlyphOf(card.Size.Value, 15f) : null;
                float extra = sized != null ? sized.Width + 8f : 0f;
                float left = r.X + (r.Width - width - extra - 24f) / 2f;
                DownArrow(p, left + 8f, cy - 1f, c.Text);
                p.TextMiddle(label, left + 24f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                if (sized != null) p.DrawGlyph(sized, left + 24f + width + 8f, cy, UiPainter.TextAnchor.CapitalsMiddle, c.Muted);
                return (r, default);
            }

            var cancel = new RectangleF(r.Right - r.Height, r.Y, r.Height, r.Height);
            var rest = new RectangleF(r.X, r.Y, r.Width - r.Height - 6f, r.Height);
            if (job.Failed)
            {
                p.Outline(rest, 10f, 2f, c.Danger);
                p.TextMiddle(Texts.GetMaps.TryAgain(), rest.X + rest.Width / 2f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            }
            else
            {
                var track = UiPainter.Over(c.Edge, c.Raised);
                p.Fill(rest, track, 10f);
                if (job.Fraction > 0f)
                    p.Fill(new RectangleF(rest.X, rest.Y, rest.Width * job.Fraction, rest.Height), c.AccentWash(track, 0.38f, c.Text), 10f);
                Line(p, job.Progress.Value, rest.Width - 10f, rest.X + rest.Width / 2f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold,
                    TextAlign.Centre, UiTextRole.Button);
            }
            p.Panel(cancel, raised: true);
            Cross(p, cancel.X + cancel.Width / 2f, cy, c.Text);
            return (rest, cancel);
        }

        // ---------------------------------------------------------------- the facts about one map

        private void DrawDetails(UiPainter p, GetMapsViewModel m, double preview)
        {
            var c = p.Skin.Colours;
            float bottom = ShowsDownloads(m) ? QueuePanel(m.Queue.Count).Y - 18f : Bottom;
            var panel = new RectangleF(SideLeft, ShopPanel.Y, SideWidth, bottom - ShopPanel.Y);
            p.Panel(panel);
            float left = panel.X + 22f, right = panel.Right - 22f;
            var thumb = new RectangleF(left, panel.Y + 20f, 150f, 150f);
            if (m.Page == GetMapsPage.Loading)
            {
                p.Skeleton(thumb, 12f);
                p.Skeleton(new RectangleF(thumb.Right + 18f, thumb.Y + 4f, 240f, 26f));
                p.Skeleton(new RectangleF(thumb.Right + 18f, thumb.Y + 44f, 160f, 17f));
                p.Skeleton(new RectangleF(thumb.Right + 18f, thumb.Y + 72f, 130f, 15f));
                p.Skeleton(new RectangleF(left, panel.Y + 188f, right - left, 42f));
                for (int i = 0; i < 3; i++) p.Skeleton(new RectangleF(left, panel.Y + 250f + i * 38f, right - left, 30f));
                return;
            }
            if (m.Current is not { } card) return;

            Cover(p, m, thumb, card.Cover, card.Seed, 12f);
            var play = new RectangleF(thumb.Right - 50f, thumb.Bottom - 52f, 42f, 42f);
            PreviewButton(p, m, card, play, preview, thumb);
            Add(GetMapsHitKind.DetailPreview, -1, play);

            // What the details say changes with every step of the mark, which a held arrow makes many of.
            using var priority = p.WithTextPriority(TextPriority.Budgeted);
            float x = thumb.Right + 18f, room = right - x;
            Line(p, card.Title, room, x, thumb.Y + 16f, 24f, c.Text, FontFace.Display, FontWeight.Bold);
            Line(p, card.Artist, room, x, thumb.Y + 48f, 17f, c.Muted);
            Line(p, card.Mapped.Value, room, x, thumb.Y + 74f, 15f, c.Muted);
            // The second chip stands after the first, so it waits for it.
            if (p.TryChip(card.Length, x, thumb.Y + 94f, 26f, c.Text, c.Raised) is { } length && card.Explicit)
                p.Chip(Texts.GetMaps.ExplicitContent(), x + length + 6f, thumb.Y + 94f, 26f, c.Text, c.Raised);

            var (action, cancel) = ActionButton(p, m, card, new RectangleF(left, thumb.Bottom + 16f, right - left, 42f), size: true);
            Add(GetMapsHitKind.DetailAction, -1, action);
            if (cancel.Width > 0f) Add(GetMapsHitKind.DetailCancel, -1, cancel);

            float top = thumb.Bottom + 72f;
            p.Divider(left, top, right - left);

            // The facts have their room first; the difficulties take what is left.
            int facts = 1 + (m.ManyGames ? 1 : 0) + (card.Language.Length > 0 ? 1 : 0) + (card.Release.Length > 0 ? 1 : 0) + 1
                + card.Credits.Count + (card.MoreCredits != null ? 1 : 0) + (card.Added != null ? 1 : 0);
            float space = panel.Bottom - 10f - (top + 8f) - (facts * FactRow + 18f);
            float y = Levels(p, m, card, left, right, top + 8f, Math.Max(1, (int)(space / DetailLevel)));

            p.Divider(left, y + 4f, right - left);
            y += 18f;
            float value = left + 92f;
            void Fact(string label, string text)
            {
                if (y > panel.Bottom - 8f) return;
                if (label.Length > 0) p.TextMiddle(label, left, y, 15f, c.Muted);
                Line(p, text, right - value, value, y, 15f, c.Text);
                y += FactRow;
            }
            if (m.ManyGames) Fact(Texts.GetMaps.GameFilter(), card.Game.Value);
            if (card.Language.Length > 0) Fact(Texts.GetMaps.LanguageFilter(), card.Language);
            if (card.Release.Length > 0) Fact(Texts.GetMaps.ReleaseFact(), card.Release);
            Fact(Texts.GetMaps.MusicFact(), card.Artist);
            Fact(Texts.GetMaps.MapperFact(), card.Mapper);
            for (int i = 0; i < card.Credits.Count; i++) Fact(i == 0 ? Texts.GetMaps.CreditsFact() : "", card.Credits[i]);
            if (card.MoreCredits is { } more) Fact("", more.Value);
            if (card.Added is { } added) Fact(Texts.GetMaps.AddedFact(), added.Value);
        }

        // One row for each difficulty, those of the chosen mode first; the last row counts what does not fit.
        private float Levels(UiPainter p, GetMapsViewModel m, MapCard card, float left, float right, float y, int rows)
        {
            var c = p.Skin.Colours;
            int total = 0;
            for (int s = 0; s < card.Sets.Count; s++) total += card.Sets[s].Total;
            int show = total > rows ? rows - 1 : total;
            int drawn = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int s = 0; s < card.Sets.Count && drawn < show; s++)
                {
                    var set = card.Sets[s];
                    if ((set.Mode == m.Mode) != (pass == 0)) continue;
                    for (int i = 0; i < set.Chips.Count && drawn < show; i++)
                    {
                        var chip = set.Chips[i];
                        float cy = y + DetailLevel / 2f;
                        float name = left;
                        if (m.ManyModes)
                        {
                            if (i == 0)
                            {
                                if (drawn > 0) p.Divider(left, y, right - left);
                                Line(p, set.Label.Value, 102f, left, cy, 15f, c.Muted);
                            }
                            name += 108f;
                        }
                        float notes = right - 104f;
                        var rating = RatingOf(p, chip);
                        float width = ChipWidth(rating);
                        Chip(p, chip, rating, notes - 12f - width, cy - 12f);
                        Line(p, chip.Name, notes - 24f - width - name, name, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                        Line(p, chip.Notes.Value, 100f, right, cy, 15f, c.Text, align: TextAlign.Right);
                        y += DetailLevel;
                        drawn++;
                    }
                }
            }
            if (total > drawn)
            {
                Ready(p, Hidden(total - drawn), left, y + DetailLevel / 2f, 15f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                y += DetailLevel;
            }
            return y;
        }

        // ---------------------------------------------------------------- downloads

        // Without an account, a download and a measured free space there is nothing to show at the bottom right. With an account
        // the box is there before the day's limit is known.
        private static bool ShowsDownloads(GetMapsViewModel m) => m.Queue.Count > 0 || m.FreeLine != null || m.Account != null;

        private void DrawDownloads(UiPainter p, GetMapsViewModel m)
        {
            if (!ShowsDownloads(m)) return;
            var c = p.Skin.Colours;
            var panel = QueuePanel(m.Queue.Count);
            p.Panel(panel);
            float left = panel.X + 18f, right = panel.Right - 18f;
            if (m.Queue.Count > 0) p.Divider(left, panel.Bottom - QueueFoot, right - left);
            void FootLine(int row, string label, string value, bool low, bool explained)
            {
                float middle = panel.Bottom - 24f - (1 - row) * FootRow;
                var colour = low ? Warning(p, c.Surface) : c.Muted;
                float after = left + p.TextMiddle(label, left, middle, 15f, colour);
                if (explained) p.InfoIcon(after + 7f + InfoSize / 2f, middle, InfoSize, colour);
                p.TextMiddle(value, right, middle, 15f, low ? colour : c.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Right);
            }
            if (m.FreeLine is { } free) FootLine(0, Texts.GetMaps.FreeSpace(), free.Value, m.ShortLine != null || m.Free < LittleFreeBytes, explained: false);
            if (m.DownloadLimit is { } limit)
            {
                FootLine(1, Texts.GetMaps.DownloadLimit(), limit.Left.Value, limit.Few, explained: true);
                Add(GetMapsHitKind.DownloadLimit, -1, LimitRow);
            }
            if (m.Queue.Count == 0) return;

            using var priority = p.WithTextPriority(TextPriority.Budgeted);
            float cy = panel.Y + 26f;
            float x = left + p.TextMiddle(Texts.GetMaps.DownloadsHeading(), left, cy, 18f, c.Text, FontFace.Display, FontWeight.Bold) + 10f;
            float end = right;
            if (m.AnyFinished) end = HeaderButton(p, Texts.GetMaps.ClearFinished(), end, cy, GetMapsButton.ClearFinished);
            if (m.AnyActive) end = HeaderButton(p, m.AllPaused ? Texts.GetMaps.ResumeAll() : Texts.GetMaps.PauseAll(), end, cy, GetMapsButton.PauseAll);
            if (m.LeftLine is { } count) Line(p, count.Value, end - x - 4f, x, cy, 14f, c.Muted, role: UiTextRole.RowLabel);

            var list = QueueList(m.Queue.Count);
            Add(GetMapsHitKind.QueueArea, -1, list);
            p.Renderer.PushScissor(list);
            int first = Math.Clamp((int)(m.QueueScroll / QueuePitch), 0, m.Queue.Count - 1);
            for (int i = first; i < m.Queue.Count; i++)
            {
                var row = new RectangleF(list.X, list.Y + i * QueuePitch - m.QueueScroll, list.Width, QueuePitch);
                if (row.Y >= list.Bottom) break;
                DrawJob(p, m, m.Queue[i], i, row, list);
            }
            p.Renderer.PopScissor();
            Scrollbar(p, new RectangleF(list.Right + 4f, list.Y, 4f, list.Height), m.QueueScroll, m.Queue.Count * QueuePitch);
        }

        // What the day's limit is, over the free space, while the pointer is on its line or the keyboard focus. It stays at the
        // right side of the page, clear of the bar under the maps with its download button.
        private void DrawLimitTip(UiPainter p, GetMapsViewModel m)
        {
            bool pointed = m.Hover is { } at && LimitRow.Contains(at);
            if (m.DownloadLimit is not { } limit || !(pointed || focused is (GetMapsHitKind.DownloadLimit, _))) return;
            var colour = p.Skin.Colours.Surface;
            string allowed = limit.Allowed.Value;
            var taken = wrapped.Lines(p, limit.Taken.Value, SideWidth - 2f * TipPad, TipText, maxLines: 3);
            float width = p.Measure(allowed, TipHeading, FontFace.Text, FontWeight.SemiBold);
            for (int i = 0; i < taken.Count; i++) width = Math.Max(width, p.Measure(taken[i], TipText));

            float height = 2f * TipPad + (1 + taken.Count) * TipLine;
            var box = new RectangleF(SideLeft, QueuePanel(0).Y - 6f - height, width + 2f * TipPad, height);
            KitControls.TooltipBox(p, box);
            float x = box.X + TipPad, middle = box.Y + TipPad + TipLine / 2f;
            p.TextMiddle(allowed, x, middle, TipHeading, colour, FontFace.Text, FontWeight.SemiBold);
            for (int i = 0; i < taken.Count; i++) p.TextMiddle(taken[i], x, middle + (i + 1) * TipLine, TipText, colour);
        }

        private float HeaderButton(UiPainter p, string label, float right, float cy, GetMapsButton button)
        {
            float width = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 14f;
            var rect = new RectangleF(right - width, cy - 13f, width, 26f);
            p.TextMiddle(label, rect.X + 7f, cy, 15f, p.Skin.Colours.AccentOn(p.Skin.Colours.Surface, UiContrastCheck.NormalText), FontFace.Text, FontWeight.SemiBold);
            Add(GetMapsHitKind.Button, (int)button, rect);
            return rect.X - 4f;
        }

        private void DrawJob(UiPainter p, GetMapsViewModel m, MapJob job, int index, RectangleF row, RectangleF list)
        {
            var c = p.Skin.Colours;
            float cy = row.Y + row.Height / 2f;
            var art = new RectangleF(row.X + 2f, cy - 21f, 42f, 42f);
            Cover(p, m, art, job.Cover, job.Seed, 8f);

            float right = row.Right - 4f;
            if (!job.Finished)
            {
                var cancel = new RectangleF(right - 34f, cy - 17f, 34f, 34f);
                p.Panel(cancel, raised: true);
                Cross(p, cancel.X + 17f, cy, c.Text);
                AddClipped(GetMapsHitKind.QueueCancel, index, cancel, list);
                right = cancel.X - 6f;
            }
            if (job.Finished || job.Failed)
            {
                string label = job.Finished ? Texts.Common.PlaySong() : Texts.GetMaps.TryAgain();
                float width = p.Measure(label, 16f, FontFace.Text, FontWeight.SemiBold) + 26f;
                var button = new RectangleF(right - width, cy - 16f, width, 32f);
                p.Button(button, label, primary: job.Finished);
                AddClipped(job.Finished ? GetMapsHitKind.QueuePlay : GetMapsHitKind.QueueRetry, index, button, list);
                right = button.X - 10f;
            }
            else
            {
                var hold = new RectangleF(right - 34f, cy - 17f, 34f, 34f);
                p.Panel(hold, raised: true);
                if (job.Paused) p.PlayIcon(hold.X + 17f, cy, 15f, c.Text);
                else p.PauseIcon(hold.X + 17f, cy, 15f, c.Text);
                AddClipped(GetMapsHitKind.QueuePause, index, hold, list);
                right = hold.X - 10f;
            }

            float x = art.Right + 12f;
            Line(p, job.Title, right - x, x, cy - 14f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
            Line(p, job.Detail.Value, right - x, x, cy + 5f, 14f, job.Failed ? Warning(p, c.Surface) : c.Muted, role: UiTextRole.RowLabel);
            if (job.Active) p.Bar(new RectangleF(x, cy + 17f, right - x, 5f), job.Fraction, c.Accent);
        }
    }
}
