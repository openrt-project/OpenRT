using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.MapDownloads;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>Where the parts of the downloads lie; one without a height is not there.</summary>
    /// <param name="Tools">The line with the whole size and the buttons for all downloads.</param>
    /// <param name="Open">Where the downloads scroll.</param>
    /// <param name="FinishedLine">The line of the finished ones.</param>
    /// <param name="Finished">Where those scroll while they are unfolded.</param>
    public readonly record struct DownloadsLayout(RectangleF Tools, RectangleF Open, RectangleF FinishedLine, RectangleF Finished);

    public sealed partial class GetMapsView
    {
        // The lines at the foot of the column: the free space, and the day's limit.
        private const float FootRow = 28f;
        private const float FootHeight = 24f + 2f * FootRow;
        private const float InfoSize = 15f;
        // The box that explains the day's limit.
        private const float TipPad = 13f, TipLine = 21f, TipHeading = 15f, TipText = 14f;

        private const float ToolsHeight = 64f, FinishedLineHeight = 48f, SideInset = 17f;
        // How many finished downloads stand under the others at once, and how many when there are no others.
        private const int FinishedRows = 6, FinishedRowsAlone = 15;

        /// <summary>
        /// The box of the free space and the day's limit. It is there from the start, so that nothing moves when they are known.
        /// </summary>
        public static readonly RectangleF FootPanel = new(SideLeft, Bottom - FootHeight, SideWidth, FootHeight);

        /// <summary>The line of the day's limit.</summary>
        public static readonly RectangleF LimitRow = new(SideLeft + 10f, Bottom - 10f - FootRow, SideWidth - 20f, FootRow);

        /// <summary>The column that shows the marked map or the downloads.</summary>
        public static readonly RectangleF SidePanel = new(SideLeft, Top, SideWidth, FootPanel.Y - 18f - Top);

        private static readonly RectangleF TabBar = new(SideLeft + 13f, SidePanel.Y + 13f, SideWidth - 26f, 58f);
        private static readonly RectangleF DetailsArea = new(SideLeft, TabBar.Bottom - 3f, SideWidth, SidePanel.Bottom - TabBar.Bottom + 3f);

        /// <summary>Where the downloads and their buttons lie, under the tabs.</summary>
        public static readonly RectangleF DownloadsArea = new(SideLeft, TabBar.Bottom + 5f, SideWidth, SidePanel.Bottom - TabBar.Bottom - 5f);

        /// <summary>Where the parts of the downloads lie.</summary>
        /// <param name="showFinished">Whether the player has unfolded the finished ones.</param>
        /// <param name="anyFinished">Whether there is one, also one that still has its place among the others.</param>
        public static DownloadsLayout LayoutOf(DownloadList list, bool showFinished, bool anyFinished)
        {
            var area = DownloadsArea;
            var tools = new RectangleF(area.X, area.Y, area.Width, list.HasTools ? ToolsHeight : 0f);
            float top = list.HasTools ? tools.Bottom : area.Y + 9f;
            float left = area.X + 9f, width = area.Width - 26f;
            bool alone = list.Open.Count == 0;
            int rows = list.ShowsFinished(showFinished) ? Math.Min(list.Finished.Count, alone ? FinishedRowsAlone : FinishedRows) : 0;
            float listed = rows * DownloadList.FinishedHeight;
            float line = alone ? top : area.Bottom - FinishedLineHeight - listed - (rows > 0 ? 6f : 0f);
            if (!anyFinished) line = area.Bottom - 6f;
            float below = Math.Min(listed, area.Bottom - 6f - line - FinishedLineHeight);
            return new DownloadsLayout(tools,
                new RectangleF(left, top, width, Math.Max(0f, line - top)),
                new RectangleF(area.X + SideInset, line, area.Width - 2f * SideInset, anyFinished ? FinishedLineHeight : 0f),
                new RectangleF(left, line + FinishedLineHeight, width, Math.Max(0f, below)));
        }

        private static DownloadsLayout LayoutOf(GetMapsViewModel m) => LayoutOf(m.Downloads, m.ShowFinished, m.Summary.Finished > 0);

        // How much of the list a question over it hides, and what the words of the list need to stay readable under it.
        private const float DimUnderQuestion = 0.3f;
        private const double ContrastUnderQuestion = 7.0;
        private double leastContrast = UiContrastCheck.NormalText;

        // What the button under the pointer does, drawn over everything once the page is there.
        private (string Text, RectangleF Button)? tip;

        private void DrawSide(UiPainter p, GetMapsViewModel m, double preview)
        {
            p.Panel(SidePanel);
            DrawSideTabs(p, m);
            if (m.Side == GetMapsSide.Map) DrawDetails(p, m, preview);
            else DrawDownloads(p, m);
            DrawFoot(p, m);
        }

        // ---------------------------------------------------------------- the tabs

        private void DrawSideTabs(UiPainter p, GetMapsViewModel m)
        {
            var c = p.Skin.Colours;
            p.Fill(TabBar, c.Background, 12f);
            var map = new RectangleF(TabBar.X + 4f, TabBar.Y + 4f, 116f, TabBar.Height - 8f);
            var downloads = new RectangleF(map.Right + 4f, map.Y, TabBar.Right - map.Right - 8f, map.Height);
            bool onMap = m.Side == GetMapsSide.Map;
            var chosen = onMap ? map : downloads;
            p.Fill(new RectangleF(chosen.X, chosen.Y + 2f, chosen.Width, chosen.Height), c.Lip, 9f);
            p.Fill(chosen, UiPainter.Over(c.Edge, c.Raised), 9f);
            p.Fill(UiPainter.Inset(chosen, 1f), c.Raised, 8f);

            // The words of the other tab are quieter until the pointer is on it.
            var quiet = UiColourMath.ReadableOn(c.Muted, UiContrastCheck.NormalText, c.Background);
            bool Under(RectangleF r) => m.Hover is { } at && r.Contains(at);
            p.TextMiddle(Texts.GetMaps.MapTab(), map.X + map.Width / 2f, map.Y + map.Height / 2f, 15.5f,
                onMap || Under(map) ? c.Text : quiet, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            Add(GetMapsHitKind.SideTab, (int)GetMapsSide.Map, map);

            var s = m.Summary;
            var under = onMap ? c.Background : c.Raised;
            var text = !onMap || Under(downloads) ? c.Text : quiet;
            bool bar = s.Active > 0;
            float left = downloads.X + 14f, right = downloads.Right - 14f;
            float cy = bar ? downloads.Y + 19f : downloads.Y + downloads.Height / 2f;
            DownArrow(p, left + 8f, cy - 1f, text);
            float x = left + 25f;
            x += p.TextMiddle(Texts.GetMaps.DownloadsHeading(), x, cy, 15.5f, text, FontFace.Text, FontWeight.SemiBold);
            using (p.WithTextPriority(TextPriority.Budgeted))
            {
                if (s.FailedLine is { } failed)
                    x += 8f + p.TextMiddle(failed.Value, x + 8f, cy, 14f, Warning(p, under), FontFace.Text, FontWeight.SemiBold);
                if (s.State is { } state)
                    Line(p, state.Value, right - x - 8f, right, cy, 14f, UiColourMath.ReadableOn(c.Muted, UiContrastCheck.NormalText, under),
                        FontFace.Text, FontWeight.Medium, TextAlign.Right, UiTextRole.RowLabel);
            }
            if (bar) p.Bar(new RectangleF(left, downloads.Y + 35f, right - left, 5f), s.Share, s.Still ? c.Muted : c.Accent);
            Add(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads, downloads);
        }

        // ---------------------------------------------------------------- the free space and the day's limit

        private void DrawFoot(UiPainter p, GetMapsViewModel m)
        {
            var c = p.Skin.Colours;
            p.Panel(FootPanel);
            float left = FootPanel.X + 18f, right = FootPanel.Right - 18f;
            void FootLine(int row, string label, string value, bool low, bool explained)
            {
                float middle = FootPanel.Bottom - 24f - (1 - row) * FootRow;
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
            var box = new RectangleF(SideLeft, FootPanel.Y - 6f - height, width + 2f * TipPad, height);
            KitControls.TooltipBox(p, box);
            float x = box.X + TipPad, middle = box.Y + TipPad + TipLine / 2f;
            p.TextMiddle(allowed, x, middle, TipHeading, colour, FontFace.Text, FontWeight.SemiBold);
            for (int i = 0; i < taken.Count; i++) p.TextMiddle(taken[i], x, middle + (i + 1) * TipLine, TipText, colour);
        }

        // ---------------------------------------------------------------- the downloads

        private void DrawDownloads(UiPainter p, GetMapsViewModel m)
        {
            using var priority = p.WithTextPriority(TextPriority.Budgeted);
            bool asking = m.Panel == GetMapsPanel.CancelAll;
            leastContrast = asking ? ContrastUnderQuestion : UiContrastCheck.NormalText;
            if (m.Queue.Count == 0)
            {
                DrawNoDownloads(p);
                return;
            }
            var layout = LayoutOf(m);
            var list = m.Downloads;
            if (list.HasTools) DrawTools(p, m, layout.Tools);
            if (list.Open.Count > 0) DrawRows(p, m, 0, list.Open, layout.Open, m.QueueScroll, list.OpenHeight);
            if (m.Summary.FinishedLine is { } finished)
            {
                DrawFinishedLine(p, m, finished.Value, layout.FinishedLine);
                if (layout.Finished.Height > 0f)
                    DrawRows(p, m, 1, list.Finished, layout.Finished, m.FinishedScroll, list.Finished.Count * DownloadList.FinishedHeight);
            }
            if (asking && m.CancelQuestion is { } question) DrawQuestion(p, question.Value, layout.Open.Y);
        }

        // Over the list, which is dimmed and takes no press while the question is there.
        private void DrawQuestion(UiPainter p, string question, float top)
        {
            var c = p.Skin.Colours;
            var under = new RectangleF(SidePanel.X + 1f, top, SidePanel.Width - 2f, SidePanel.Bottom - 1f - top);
            p.Fill(under, c.Surface.MultiplyAlpha(DimUnderQuestion), 11f);
            Add(GetMapsHitKind.PanelArea, -1, under);
            tip = null;

            const float Pad = 18f, LineHeight = 22f, KeyHeight = 38f;
            float room = SideWidth - 2f * SideInset - 2f * Pad;
            var lines = Balanced(p, Texts.GetMaps.CancelAllDetail(), room, 15f);
            var card = new RectangleF(SideLeft + SideInset, top + 10f, SideWidth - 2f * SideInset, 16f + 26f + 3f + lines.Count * LineHeight + 14f + KeyHeight + 20f);
            // No half line of the list shows above the card or at its upper corners.
            p.Fill(new RectangleF(under.X, top, under.Width, card.Y + 14f - top), c.Surface);
            p.Panel(card, raised: true);
            float x = card.X + Pad, y = card.Y + 16f;
            Line(p, question, room, x, y + 13f, 19f, c.Text, FontFace.Text, FontWeight.Bold, role: UiTextRole.RowLabel);
            y += 29f;
            var quiet = UiColourMath.ReadableOn(c.Muted, UiContrastCheck.NormalText, c.Raised);
            for (int i = 0; i < lines.Count; i++, y += LineHeight) p.TextMiddle(lines[i], x, y + LineHeight / 2f, 15f, quiet);

            y += 14f;
            float right = AnswerKey(p, Texts.GetMaps.CancelAll(), card.Right - Pad, y, KeyHeight, GetMapsButton.ConfirmCancelAll, danger: true);
            AnswerKey(p, Texts.GetMaps.CancelAllKeep(), right, y, KeyHeight, GetMapsButton.KeepDownloads, danger: false);
        }

        private float AnswerKey(UiPainter p, string label, float right, float y, float height, GetMapsButton button, bool danger)
        {
            var c = p.Skin.Colours;
            float width = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 32f;
            var r = new RectangleF(right - width, y, width, height);
            p.Panel(r);
            if (danger) p.Outline(r, p.Skin.Shape.Radius, 1.5f, c.Danger);
            p.TextMiddle(label, r.X + width / 2f, r.Y + height / 2f, 15f, danger ? Warning(p, c.Surface) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            Add(GetMapsHitKind.Button, (int)button, r);
            return r.X - 10f;
        }

        // Lines of about the same length, so that none ends in a single word.
        private IReadOnlyList<string> Balanced(UiPainter p, string text, float room, float size)
        {
            var lines = wrapped.Lines(p, text, room, size, maxLines: 3);
            if (lines.Count != 2) return lines;
            for (float narrower = room - 10f; narrower > room / 2f; narrower -= 10f)
            {
                var next = wrapped.Lines(p, text, narrower, size, maxLines: 3);
                if (next.Count != lines.Count) break;
                lines = next;
            }
            return lines;
        }

        private static void DrawNoDownloads(UiPainter p)
        {
            var c = p.Skin.Colours;
            float cx = DownloadsArea.X + DownloadsArea.Width / 2f, cy = DownloadsArea.Y + DownloadsArea.Height / 2f;
            p.Capsule(new Vector2(cx, cy - 54f), new Vector2(cx, cy - 33f), 3f, c.Muted);
            p.Capsule(new Vector2(cx - 9f, cy - 42f), new Vector2(cx, cy - 33f), 3f, c.Muted);
            p.Capsule(new Vector2(cx + 9f, cy - 42f), new Vector2(cx, cy - 33f), 3f, c.Muted);
            p.Capsule(new Vector2(cx - 15f, cy - 21f), new Vector2(cx + 15f, cy - 21f), 3f, c.Muted);
            p.TextMiddle(Texts.GetMaps.NoDownloadsHeading(), cx, cy + 6f, 20f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
            p.TextMiddle(Texts.GetMaps.NoDownloadsHint(), cx, cy + 33f, 15f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
        }

        // How long and how large all downloads are, and the buttons for all of them.
        private void DrawTools(UiPainter p, GetMapsViewModel m, RectangleF line)
        {
            var c = p.Skin.Colours;
            var s = m.Summary;
            float cy = line.Y + line.Height / 2f, right = line.Right - SideInset;
            if (s.Unfinished > 1)
            {
                right = WordKey(p, Texts.GetMaps.CancelAll(), KeyIcon.Cross, right, cy, 32f, GetMapsHitKind.Button, (int)GetMapsButton.CancelAll);
                right = s.Active == 0 ? WordKey(p, Texts.GetMaps.TryAllAgain(), KeyIcon.Retry, right, cy, 32f, GetMapsHitKind.Button, (int)GetMapsButton.RetryAll)
                    : WordKey(p, s.AllPaused ? Texts.GetMaps.ResumeAll() : Texts.GetMaps.PauseAll(), s.AllPaused ? KeyIcon.Play : KeyIcon.Pause,
                        right, cy, 32f, GetMapsHitKind.Button, (int)GetMapsButton.PauseAll);
            }
            if (s.Total is not { } total) return;
            float left = line.X + SideInset, room = right - left - 8f;
            if (m.TimeLeft is { } time)
            {
                Line(p, time.Value, room, left, cy - 10f, 14f, c.Text, FontFace.Text, FontWeight.SemiBold, role: UiTextRole.RowLabel);
                Line(p, total.Value, room, left, cy + 10f, 14f, c.Muted, FontFace.Mono, FontWeight.Regular, role: UiTextRole.RowLabel);
            }
            else
            {
                Line(p, total.Value, room, left, cy, 14f, c.Muted, FontFace.Mono, FontWeight.Regular, role: UiTextRole.RowLabel);
            }
        }

        private void DrawFinishedLine(UiPainter p, GetMapsViewModel m, string count, RectangleF line)
        {
            var c = p.Skin.Colours;
            p.Divider(line.X, line.Y, line.Width);
            float cy = line.Y + 24f, right = line.Right;
            right = WordKey(p, Texts.GetMaps.ClearFinished(), KeyIcon.None, right, cy, 32f, GetMapsHitKind.Button, (int)GetMapsButton.ClearFinished);
            // With nothing else in the list the finished ones are always there.
            if (m.Downloads.Open.Count > 0)
            {
                WordKey(p, m.ShowFinished ? Texts.GetMaps.HideFinished() : Texts.GetMaps.ShowFinished(),
                    m.ShowFinished ? KeyIcon.Down : KeyIcon.Up, right, cy, 32f, GetMapsHitKind.Button, (int)GetMapsButton.ShowFinished);
            }
            Tick(p, line.X + 8f, cy, c.AccentOn(c.Surface));
            p.TextMiddle(count, line.X + 25f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
        }

        // A list of downloads with its headings, of which the one whose group is at the top stays there.
        private void DrawRows(UiPainter p, GetMapsViewModel m, int index, IReadOnlyList<DownloadRow> rows, RectangleF area, float scroll, float height)
        {
            var c = p.Skin.Colours;
            var list = m.Downloads;
            Add(GetMapsHitKind.QueueArea, index, area);
            p.Renderer.PushScissor(area);
            var clear = area;
            var shown = (DownloadGroup)(-1);
            for (int i = DownloadList.FirstVisible(rows, scroll); i < rows.Count; i++)
            {
                var row = rows[i];
                float top = row.Top - scroll;
                if (row.IsHeading) continue;
                if (top >= area.Height) break;
                if (row.Group != shown)
                {
                    shown = row.Group;
                    float under = index == 0 && list.HasHeading(row.Group) ? DownloadList.HeadingHeight : 0f;
                    clear = new RectangleF(area.X, area.Y + under, area.Width, Math.Max(0f, area.Height - under));
                }
                DrawJob(p, m, m.Queue[row.Place], row, new RectangleF(area.X, area.Y + top, area.Width, row.Height), clear);
            }
            for (int i = 0; index == 0 && i < list.Headings.Count; i++)
            {
                var (row, end) = list.Headings[i];
                float top = Math.Min(Math.Max(row.Top - scroll, 0f), end - scroll - DownloadList.HeadingHeight);
                if (top + DownloadList.HeadingHeight <= 0f || top >= area.Height) continue;
                DrawHeading(p, m, row, new RectangleF(area.X, area.Y + top, area.Width, DownloadList.HeadingHeight), area, c.Surface);
            }
            p.Renderer.PopScissor();
            Scrollbar(p, new RectangleF(area.Right + 5f, area.Y, 4f, area.Height), scroll, height);
        }

        private void DrawHeading(UiPainter p, GetMapsViewModel m, DownloadRow row, RectangleF r, RectangleF area, Colour4 surface)
        {
            var c = p.Skin.Colours;
            var list = m.Downloads;
            p.Fill(r, surface);
            bool failed = row.Group == DownloadGroup.Failed;
            string name = failed ? list.AllRefused ? Texts.GetMaps.DownloadDailyLimit() : Texts.GetMaps.FailedHeading()
                : m.Summary.AllPaused ? Texts.GetMaps.DownloadPaused() : Texts.GetMaps.DownloadWaiting();
            float cy = r.Y + r.Height / 2f, x = r.X + 8f;
            x += p.TextMiddle(name, x, cy, 14f, failed ? Loud(p, surface) : c.Text, FontFace.Text, FontWeight.Bold) + 9f;
            p.TextMiddle(failed ? list.FailedCount : list.WaitingCount, x, cy, 14f, Quiet(p, surface), FontFace.Mono);
            if (failed && list.CanRetryAll)
                WordKey(p, Texts.GetMaps.TryAllAgain(), KeyIcon.Retry, r.Right - 8f, cy - 1f, 26f, GetMapsHitKind.Button, (int)GetMapsButton.RetryAll, area);
        }

        private Colour4 Quiet(UiPainter p, Colour4 surface) => UiColourMath.ReadableOn(p.Skin.Colours.Muted, leastContrast, surface);

        private Colour4 Loud(UiPainter p, Colour4 surface) => UiColourMath.ReadableOn(p.Skin.Colours.Danger, leastContrast, surface);

        private void DrawJob(UiPainter p, GetMapsViewModel m, MapJob job, DownloadRow row, RectangleF r, RectangleF clear)
        {
            var c = p.Skin.Colours;
            bool small = row.Height < DownloadList.FailedHeight;
            bool under = m.Hover is { } at && r.Contains(at) && clear.Contains(at);
            bool marked = under || (focused is (GetMapsHitKind.QueueFirst or GetMapsHitKind.QueuePause or GetMapsHitKind.QueueCancel
                or GetMapsHitKind.QueuePlay or GetMapsHitKind.QueueRetry, var place) && place == row.Place);
            var surface = c.Surface;
            if (marked)
            {
                surface = UiPainter.Over(c.Text.MultiplyAlpha(0.06f), c.Surface);
                p.Fill(r, surface, 10f);
            }
            float cy = r.Y + r.Height / 2f, size = small ? 28f : 42f;
            var art = new RectangleF(r.X + 8f, cy - size / 2f, size, size);
            Cover(p, m, art, job.Cover, job.Seed, small ? 6f : 8f);

            float right = DrawButtons(p, m, job, row, r.Right - 8f, cy, clear, small, marked);
            float x = art.Right + 12f;
            var muted = Quiet(p, surface);
            bool runs = DownloadList.GroupOf(job.Item.State) == DownloadGroup.Running;
            // As on the tab: grey while nothing arrives, such as without a connection.
            var progress = job.Item.State is DownloadState.Waiting ? c.Muted : c.Accent;
            if (!small)
            {
                bool bar = runs || (row.Group == DownloadGroup.Running && job.Active);
                float up = bar ? 5f : 0f;
                Line(p, job.Title, right - x, x, cy - 10f - up, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                float detail = x;
                if (job.Finished)
                {
                    Tick(p, x + 7f, cy + 10f - up, c.AccentOn(surface));
                    detail += 20f;
                }
                Line(p, job.Detail.Value, right - detail, detail, cy + 10f - up, 14f, job.Failed ? Loud(p, surface) : muted, role: UiTextRole.RowLabel);
                if (bar) p.Bar(new RectangleF(x, cy + 18f, right - x, 5f), job.Fraction, progress);
                return;
            }

            // Why one failed stands where the artist does, unless the heading over it says so.
            bool reason = job.Failed && !(row.Group == DownloadGroup.Failed && m.Downloads.AllRefused);
            bool kept = job.Item.State is DownloadState.Done { Outcome: DownloadOutcome.KeptPlayerCopy };
            if (!kept)
            {
                float width = Ready(p, SideOf(job, m.AllPaused), right, cy, 14f, muted, FontFace.Mono, FontWeight.Regular, TextAlign.Right);
                right -= Math.Max(width, 60f);
                if (job.Finished && row.Group != DownloadGroup.Finished)
                {
                    Tick(p, right - 10f, cy, c.AccentOn(surface));
                    right -= 20f;
                }
                right -= 12f;
            }
            float room = right - x;
            string second = reason || kept ? job.Detail.Value : job.Artist;
            float title = Line(p, job.Title, second.Length > 0 ? room * (reason || kept ? 0.5f : 0.65f) : room, x, cy, 14.5f, c.Text,
                FontFace.Text, FontWeight.SemiBold);
            // The artist has the room that the title leaves, so it waits for it.
            if (title > 0f && second.Length > 0 && room - title > 40f)
                Line(p, second, room - title - 9f, x + title + 9f, cy, 14f, reason ? Loud(p, surface) : muted);
            if (runs && job.Fraction > 0f)
                p.Fill(new RectangleF(r.X + 48f, r.Bottom - 5f, Math.Max(3f, (r.Width - 60f) * job.Fraction), 3f), progress, 1.5f);
        }

        // What stands before the buttons of a small line: how far it is, or how large.
        private static string SideOf(MapJob job, bool allPaused) => job.Item.State switch
        {
            DownloadState.Paused => !allPaused ? Texts.GetMaps.DownloadPaused() : job.Fraction > 0f ? job.Percent.Value : job.Size.Value,
            DownloadState.Queued or DownloadState.Failed or DownloadState.Done => job.Size.Value,
            _ => job.Progress.Value
        };

        // The buttons of a download, from the right; returns where its words end.
        private float DrawButtons(UiPainter p, GetMapsViewModel m, MapJob job, DownloadRow row, float right, float cy, RectangleF clear,
            bool small, bool marked)
        {
            float side = small ? 30f : 32f, gap = small ? 2f : 6f;
            // In a small line the buttons stay flat until the pointer or the focus is on it.
            bool raised = !small || marked;

            float Key(GetMapsHitKind kind, KeyIcon icon, string words)
            {
                var r = new RectangleF(right - side, cy - side / 2f - 1f, side, side);
                IconKey(p, m, r, icon, raised, words, clear);
                AddClipped(kind, row.Place, r, clear);
                return r.X - gap;
            }

            if (job.Finished)
            {
                // Where the player has just seen the buttons to pause and to cancel, a late press must not start a song.
                if (row.Group != DownloadGroup.Finished) right -= 2f * (side + gap);
                return WordKey(p, Texts.Common.PlaySong(), KeyIcon.Play, right, cy - 1f, 28f, GetMapsHitKind.QueuePlay, row.Place, clear) - 4f;
            }
            right = Key(GetMapsHitKind.QueueCancel, KeyIcon.Cross, Texts.GetMaps.CancelDownload());
            if (job.Failed)
            {
                return small
                    ? Key(GetMapsHitKind.QueueRetry, KeyIcon.Retry, Texts.GetMaps.TryAgain()) - 8f
                    : WordKey(p, Texts.GetMaps.TryAgain(), KeyIcon.None, right, cy - 1f, 32f, GetMapsHitKind.QueueRetry, row.Place, clear) - 4f;
            }
            if (job.Item.State is not DownloadState.Installing)
            {
                right = job.Paused
                    ? Key(GetMapsHitKind.QueuePause, KeyIcon.Play, Texts.GetMaps.ResumeDownload())
                    : Key(GetMapsHitKind.QueuePause, KeyIcon.Pause, Texts.GetMaps.PauseDownload());
            }
            if (small && job.Waits)
            {
                // The first one has the room as well, so that the sizes stand in one column.
                right = m.Downloads.Offers(row, job, DownloadButton.First)
                    ? Key(GetMapsHitKind.QueueFirst, KeyIcon.First, Texts.GetMaps.DownloadNext()) : right - side - gap;
            }
            return right - (small ? 8f : 4f);
        }

        // ---------------------------------------------------------------- small buttons

        private enum KeyIcon
        {
            None,
            Play,
            Pause,
            Retry,
            Cross,
            First,
            Up,
            Down
        }

        private static void DrawIcon(UiPainter p, KeyIcon icon, float cx, float cy, Colour4 colour)
        {
            switch (icon)
            {
                case KeyIcon.Play:
                    p.PlayIcon(cx, cy, 15f, colour);
                    break;
                case KeyIcon.Pause:
                    p.PauseIcon(cx, cy, 15f, colour);
                    break;
                case KeyIcon.Retry:
                    p.RetryIcon(cx, cy, 18f, colour);
                    break;
                case KeyIcon.Cross:
                    Cross(p, cx, cy, colour);
                    break;
                case KeyIcon.First:
                    p.Capsule(new Vector2(cx - 6f, cy - 6.5f), new Vector2(cx + 6f, cy - 6.5f), 2f, colour);
                    p.Capsule(new Vector2(cx, cy - 2f), new Vector2(cx, cy + 7f), 2f, colour);
                    p.Capsule(new Vector2(cx - 4f, cy + 2f), new Vector2(cx, cy - 2f), 2f, colour);
                    p.Capsule(new Vector2(cx + 4f, cy + 2f), new Vector2(cx, cy - 2f), 2f, colour);
                    break;
                case KeyIcon.Up or KeyIcon.Down:
                    KitControls.Chevron(p, cx, cy, icon == KeyIcon.Up, colour);
                    break;
            }
        }

        // A button that is a drawing alone; a box over it says what it does while the pointer is on it.
        private void IconKey(UiPainter p, GetMapsViewModel m, RectangleF r, KeyIcon icon, bool raised, string words, RectangleF clear)
        {
            var c = p.Skin.Colours;
            if (raised) p.Panel(r, raised: true);
            DrawIcon(p, icon, r.X + r.Width / 2f, r.Y + r.Height / 2f, raised ? c.Text : c.Muted);
            if (m.Hover is { } at && r.Contains(at) && clear.Contains(at)) tip = (words, r);
        }

        // A button with a word, which ends at this place; returns where the next one ends. In a list it can be pressed only where
        // the list shows it.
        private float WordKey(UiPainter p, string label, KeyIcon icon, float right, float cy, float height, GetMapsHitKind kind, int index,
            RectangleF? clear = null)
        {
            var c = p.Skin.Colours;
            float drawing = icon == KeyIcon.None ? 0f : 23f;
            float width = p.Measure(label, 14.5f, FontFace.Text, FontWeight.SemiBold) + drawing + 24f;
            var r = new RectangleF(right - width, cy - height / 2f, width, height);
            p.Panel(r, raised: true);
            if (icon != KeyIcon.None) DrawIcon(p, icon, r.X + 20f, cy, c.Text);
            p.TextMiddle(label, r.X + 12f + drawing, cy, 14.5f, c.Text, FontFace.Text, FontWeight.SemiBold);
            if (clear is { } area) AddClipped(kind, index, r, area);
            else Add(kind, index, r);
            return r.X - 8f;
        }

        private void DrawKeyTip(UiPainter p)
        {
            if (tip is not (var words, var button)) return;
            float width = p.Measure(words, 14f, FontFace.Text, FontWeight.SemiBold) + 22f;
            float x = Math.Min(SideLeft + SideWidth - width, button.X + button.Width / 2f - width / 2f);
            var box = new RectangleF(x, button.Y - 36f, width, 28f);
            KitControls.TooltipBox(p, box);
            p.TextMiddle(words, box.X + 11f, box.Y + 14f, 14f, p.Skin.Colours.Surface, FontFace.Text, FontWeight.SemiBold);
        }

        // ---------------------------------------------------------------- key hints

        private static void DrawHints(UiPainter p, GetMapsViewModel m)
        {
            float cy = Height - 29f, x = ShopPanel.X;
            var colour = p.OnBackdropMuted;
            void Hint(string key, string label) => x += p.KeyHint(x, cy, key, label, colour) + 24f;

            if (m.Panel == GetMapsPanel.CancelAll)
            {
                Hint("Enter", m.PanelCursor == 0 ? Texts.GetMaps.CancelAllKeep() : Texts.GetMaps.CancelAll());
                Hint("←→", Texts.GetMaps.ButtonsHint());
                Hint("Esc", Texts.GetMaps.CancelAllKeep());
                return;
            }
            if (m.Focus == GetMapsFocus.Queue && m.FocusedJob >= 0 && m.FocusedJob < m.Queue.Count)
            {
                var job = m.Queue[m.FocusedJob];
                // One that is being put into the library has no main button.
                if (job.Item.State is not DownloadState.Installing || m.FocusIndex != (int)DownloadButton.Main)
                    Hint("Enter", LabelOf(job, (DownloadButton)m.FocusIndex));
                if (!job.Finished) Hint("←→", Texts.GetMaps.ButtonsHint());
                if (job.Waits) Hint("Ctrl+Home", Texts.GetMaps.DownloadNext());
                if (!job.Finished) Hint("Del", Texts.GetMaps.CancelDownload());
                Hint("Esc", Texts.GetMaps.MapsHint());
                return;
            }
            if (m.Focus is GetMapsFocus.SideTabs or GetMapsFocus.QueueHeader or GetMapsFocus.Queue or GetMapsFocus.QueueDone)
            {
                Hint("Enter", Texts.Common.PickHighlighted());
                Hint("←→", Texts.GetMaps.ButtonsHint());
                Hint("Esc", Texts.GetMaps.MapsHint());
                return;
            }
            Hint("Enter", Texts.GetMaps.DownloadOrPlayHint());
            Hint("Space", Texts.GetMaps.PreviewHint());
            Hint("Shift+Enter", Texts.GetMaps.ChooseHint());
            if (m.Chosen.Count > 0) Hint("Ctrl+Enter", Texts.GetMaps.DownloadChosenHint());
            Hint("Ctrl+J", Texts.GetMaps.DownloadsHeading());
            Hint("Esc", Texts.Common.LeaveScreen());
        }

        private static string LabelOf(MapJob job, DownloadButton button) => button switch
        {
            DownloadButton.First => Texts.GetMaps.DownloadNext(),
            DownloadButton.Cancel => Texts.GetMaps.CancelDownload(),
            _ => job.Finished ? Texts.Common.PlaySong()
                : job.Failed ? Texts.GetMaps.TryAgain()
                : job.Paused ? Texts.GetMaps.ResumeDownload()
                : Texts.GetMaps.PauseDownload()
        };
    }
}
