using System;
using System.Collections.Generic;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using Veldrid;

namespace OpenRT.UI.Screens
{
    // The column at the right: its two tabs, and the list of downloads with its focus and its order.
    public sealed partial class GetMapsScreen
    {
        // How long after the player has left the list it puts itself in order, so that crossing its edge moves nothing.
        private const double OrderAfterMs = 300.0;
        // How far a notch of the wheel moves the downloads, and by how many a page key goes.
        private const float QueueNotch = 56f;
        private const int QueuePage = 8;

        private GetMapsSide side;
        // Whether the keyboard came to the downloads from the map, which shows again when it leaves.
        private bool cameFromMap;
        private DownloadList list = DownloadList.Empty;
        private DownloadSummary summary = DownloadSummary.None;
        private readonly DownloadPace pace = new();
        private bool showFinished;
        private float queueScroll, finishedScroll;
        // The map whose download has the focus, 0 for the heading of the failed ones, and the button last chosen on it.
        private long focusedMap;
        private DownloadButton focusedButton = DownloadButton.Main;
        // Whether the focused download is still to be brought into view.
        private bool revealing;
        // Whether the list keeps its lines because the player is at it, and since when the player has been away.
        private bool held;
        private double? awaySinceMs;
        // Whether the list puts itself in order at the next change although it is held, for what a press did to all downloads.
        private bool settling;
        // The bytes that have arrived since the page was made, and those of the finished downloads taken off the list.
        private long arrived, dismissed;

        private bool FinishedShown => list.ShowsFinished(showFinished);

        private bool IsInDownloads => focus is GetMapsFocus.SideTabs or GetMapsFocus.QueueHeader or GetMapsFocus.Queue or GetMapsFocus.QueueDone;

        private bool HasQueueHeader => side == GetMapsSide.Downloads && list.HasTools && summary.Unfinished > 1;

        private bool HasQueueLines => !IsUnavailable && side == GetMapsSide.Downloads && (list.Open.Count > 0 || FinishedShown);

        private bool HasFinishedLine => side == GetMapsSide.Downloads && summary.Finished > 0;

        private DownloadsLayout Layout => GetMapsView.LayoutOf(list, showFinished, summary.Finished > 0);

        private void OpenSide()
        {
            side = GetMapsSide.Map;
            cameFromMap = false;
            focusedButton = DownloadButton.Main;
            held = false;
            awaySinceMs = null;
            pace.Reset();
            list = DownloadList.Sorted(queue, places);
        }

        // ---------------------------------------------------------------- the list

        // The list keeps its lines while the pointer or the focus is on it, and puts itself in order when both have left.
        private void UpdateHold(double now)
        {
            bool at = side == GetMapsSide.Downloads && !SignInShows && queue.Count > 0
                && ((hover is { } point && GetMapsView.DownloadsArea.Contains(point))
                    || focus is GetMapsFocus.QueueHeader or GetMapsFocus.Queue or GetMapsFocus.QueueDone);
            if (at)
            {
                held = true;
                awaySinceMs = null;
            }
            else if (held)
            {
                awaySinceMs ??= now;
                if (now - awaySinceMs < OrderAfterMs) return;
                held = false;
                awaySinceMs = null;
                list = DownloadList.Sorted(queue, places);
                changes++;
            }
        }

        private void UpdatePace(double now)
        {
            if (pace.Measure(now, summary.Receives && !summary.Offline, arrived, summary.Rest)) changes++;
        }

        private void UpdateList()
        {
            var before = list;
            list = held && !settling ? list.Kept(queue, places) : DownloadList.Sorted(queue, places);
            if (focus == GetMapsFocus.Queue && !IsLine(focusedMap)) FocusNearest(before);
            // With nothing to fold the line of the finished ones has only its second button.
            if (focus == GetMapsFocus.QueueDone && !list.FoldsFinished) focusIndex = 1;
        }

        private void UpdateScroll()
        {
            var layout = Layout;
            if (revealing)
            {
                revealing = false;
                Reveal(layout);
            }
            queueScroll = Math.Clamp(queueScroll, 0f, Math.Max(0f, list.OpenHeight - layout.Open.Height));
            finishedScroll = Math.Clamp(finishedScroll, 0f, Math.Max(0f, list.Finished.Count * DownloadList.FinishedHeight - layout.Finished.Height));
        }

        private void Reveal(DownloadsLayout layout)
        {
            if (list.RowOf(focusedMap) is not { } row)
            {
                foreach (var (heading, _) in list.Headings)
                {
                    if (heading.Group == DownloadGroup.Failed) queueScroll = Shown(queueScroll, heading.Top, heading.Height, 0f, layout.Open.Height);
                }
            }
            else if (row.Group == DownloadGroup.Finished)
            {
                finishedScroll = Shown(finishedScroll, row.Top, row.Height, 0f, layout.Finished.Height);
            }
            else
            {
                // The heading of its group covers the top of the list.
                queueScroll = Shown(queueScroll, row.Top, row.Height, list.HasHeading(row.Group) ? DownloadList.HeadingHeight : 0f, layout.Open.Height);
            }
        }

        // The scroll nearest to this one that shows a line of the list whole.
        private static float Shown(float scroll, float top, float height, float covered, float room) =>
            Math.Max(Math.Min(scroll, top - covered), top + height - room);

        // ---------------------------------------------------------------- its focus

        // Whether the list has a line with buttons for this map, or for 0 the heading with its own button.
        private bool IsLine(long number) => number == 0
            ? list.CanRetryAll
            : list.RowOf(number) is { } row && (row.Group != DownloadGroup.Finished || FinishedShown);

        // The focused download is gone: the one below it has the focus, else the one above. With none left the maps have it.
        private void FocusNearest(DownloadList before)
        {
            var lines = before.LinesWithButtons(before.ShowsFinished(showFinished));
            int at = lines.IndexOf(focusedMap);
            long? next = null;
            for (int i = at + 1; i < lines.Count && next == null; i++)
            {
                if (IsLine(lines[i])) next = lines[i];
            }
            for (int i = at - 1; i >= 0 && next == null; i--)
            {
                if (IsLine(lines[i])) next = lines[i];
            }
            if (next == null && list.LinesWithButtons(FinishedShown) is { Count: > 0 } left) next = left[0];
            if (next is { } number) FocusLine(number);
            else LeaveDownloads();
        }

        // The buttons for all downloads or the line of the finished ones have gone, or the tab they stand on.
        private void LeaveGoneControl()
        {
            if (HasQueueLines && focus is GetMapsFocus.QueueHeader) FocusLine(list.LinesWithButtons(FinishedShown)[0]);
            else if (HasQueueLines && focus is GetMapsFocus.QueueDone) FocusLine(list.LinesWithButtons(FinishedShown)[^1]);
            else LeaveDownloads();
        }

        private void FocusLine(long number)
        {
            focus = GetMapsFocus.Queue;
            focusedMap = number;
            revealing = true;
            changes++;
        }

        private void FocusFinishedLine()
        {
            focus = GetMapsFocus.QueueDone;
            focusIndex = list.FoldsFinished ? 0 : 1;
            changes++;
        }

        private void FocusTabs(GetMapsSide which)
        {
            focus = GetMapsFocus.SideTabs;
            focusIndex = (int)which;
            changes++;
        }

        // The button that has the focus: the one last chosen, or on a download without it the one in its place.
        private DownloadButton ButtonNow => JobOf(focusedMap) is { } job && list.RowOf(focusedMap) is { } row
            ? list.Nearest(row, job, focusedButton) : DownloadButton.Main;

        private void ShowSide(GetMapsSide which)
        {
            MenuClick.AskIf(side != which);
            side = which;
            cameFromMap = false;
            if (panel != GetMapsPanel.None) panel = GetMapsPanel.None;
            changes++;
        }

        // Ctrl+J: to the downloads, on the one that had the focus last.
        private void EnterDownloads()
        {
            if (panel != GetMapsPanel.None) ClosePanel();
            cameFromMap = side == GetMapsSide.Map;
            MenuClick.AskIf(side != GetMapsSide.Downloads);
            side = GetMapsSide.Downloads;
            if (!HasQueueLines) FocusTabs(GetMapsSide.Downloads);
            else FocusLine(focusedMap != 0 && IsLine(focusedMap) ? focusedMap : list.LinesWithButtons(FinishedShown)[0]);
        }

        // Back to the maps, and to the facts about the marked one if they were there before. A panel that the pointer has opened
        // meanwhile stays.
        private void LeaveDownloads()
        {
            if (cameFromMap)
            {
                MenuClick.Ask();
                side = GetMapsSide.Map;
            }
            cameFromMap = false;
            focus = DefaultFocus();
            focusIndex = 0;
            changes++;
        }

        // The keys that only the list of downloads has.
        private bool DownloadKey(Key key, bool control)
        {
            switch (key)
            {
                case Key.Home when control:
                    MoveFocused(-int.MaxValue);
                    return true;
                case Key.Up when control:
                    MoveFocused(-1);
                    return true;
                case Key.Down when control:
                    MoveFocused(1);
                    return true;
                case Key.Delete:
                    if (JobOf(focusedMap) is { Finished: false }) CancelDownload(focusedMap);
                    return true;
                case Key.Home or Key.PageUp:
                    StepLine(key == Key.Home ? -int.MaxValue : -QueuePage);
                    return true;
                case Key.End or Key.PageDown:
                    StepLine(key == Key.End ? int.MaxValue : QueuePage);
                    return true;
                default:
                    return false;
            }
        }

        // Moves the focused download among those that wait. One that stands in the line of a download that ran before goes to
        // its own place in the list with it.
        private void MoveFocused(int by) => Move(focusedMap, by);

        private void Move(long number, int by)
        {
            if (!downloads.Move(number, by)) return;
            MenuClick.Ask();
            if (list.RowOf(number) is { Group: not DownloadGroup.Waiting }) settling = true;
            if (focus == GetMapsFocus.Queue && focusedMap == number) revealing = true;
            changes++;
        }

        // By this many lines, and no further than the first and the last.
        private void StepLine(int by)
        {
            var lines = list.LinesWithButtons(FinishedShown);
            if (lines.Count > 0) FocusLine(lines[(int)Math.Clamp((long)Math.Max(0, lines.IndexOf(focusedMap)) + by, 0, lines.Count - 1)]);
        }

        // Up and down in the column: the tabs, the buttons for all, the downloads, the line of the finished ones and those.
        private void AlongDownloads(int direction)
        {
            var open = list.LinesWithButtons(finished: false);
            bool finishedRows = HasQueueLines && FinishedShown;
            switch (focus)
            {
                case GetMapsFocus.SideTabs when direction > 0:
                    if (HasQueueHeader) FocusHeader();
                    else FocusFirstLine();
                    break;
                case GetMapsFocus.QueueHeader:
                    if (direction < 0) FocusTabs(GetMapsSide.Downloads);
                    else FocusFirstLine();
                    break;
                case GetMapsFocus.QueueDone:
                    if (direction > 0 && finishedRows) FocusLine(list.Finished[0].Number);
                    else if (direction < 0 && open.Count > 0) FocusLine(open[^1]);
                    else if (direction < 0) FocusTabs(GetMapsSide.Downloads);
                    break;
                case GetMapsFocus.Queue:
                    int at = open.IndexOf(focusedMap);
                    bool first = at == 0, last = at == open.Count - 1;
                    if (at < 0 && direction < 0 && list.Finished.Count > 0 && list.Finished[0].Number == focusedMap) FocusFinishedLine();
                    else if (first && direction < 0 && HasQueueHeader) FocusHeader();
                    else if (first && direction < 0) FocusTabs(GetMapsSide.Downloads);
                    else if (at >= 0 && last && direction > 0)
                    {
                        if (HasFinishedLine) FocusFinishedLine();
                    }
                    else StepLine(direction);
                    break;
            }

            void FocusFirstLine()
            {
                if (side != GetMapsSide.Downloads) return;
                if (open.Count > 0) FocusLine(open[0]);
                else if (HasFinishedLine) FocusFinishedLine();
            }

            void FocusHeader()
            {
                focus = GetMapsFocus.QueueHeader;
                focusIndex = 0;
                changes++;
            }
        }

        // Left and right on a download: the next of the buttons that it has.
        private void AcrossDownload(int direction)
        {
            if (JobOf(focusedMap) is not { } job || list.RowOf(focusedMap) is not { } row) return;
            for (var button = ButtonNow + direction; button is >= DownloadButton.First and <= DownloadButton.Cancel; button += direction)
            {
                if (!list.Offers(row, job, button)) continue;
                focusedButton = button;
                changes++;
                return;
            }
        }

        // ---------------------------------------------------------------- what its buttons do

        private void PressDownload()
        {
            if (focusedMap == 0)
            {
                Press(GetMapsButton.RetryAll);
                return;
            }
            if (JobOf(focusedMap) is not { } job) return;
            switch (ButtonNow)
            {
                case DownloadButton.First:
                    MoveFocused(-int.MaxValue);
                    break;
                case DownloadButton.Cancel:
                    CancelDownload(focusedMap);
                    break;
                default:
                    Main(job);
                    break;
            }
        }

        // Paused from the end of the queue, so that none behind takes the place of one that was just paused.
        private void PauseOrResumeAll()
        {
            bool resume = summary.AllPaused;
            for (int i = 0; i < queue.Count; i++)
            {
                var job = queue[resume ? i : queue.Count - 1 - i];
                if (!job.Active) continue;
                if (resume ? job.Paused : job.Item.State is not DownloadState.Installing) MenuClick.Ask();
                long number = job.Item.Number;
                pending.Enqueue(resume ? () => downloads.Resume(number) : () => downloads.Pause(number));
            }
            settling = true;
            DoPending();
        }

        private void RetryAllFailed()
        {
            foreach (var job in queue)
            {
                if (!job.Failed) continue;
                MenuClick.Ask();
                long number = job.Item.Number;
                pending.Enqueue(() => downloads.Retry(number));
            }
            settling = true;
            DoPending();
        }

        private void AskCancelAll()
        {
            if (summary.Unfinished == 0) return;
            MenuClick.Ask();
            panel = GetMapsPanel.CancelAll;
            // On the answer that changes nothing.
            panelCursor = 0;
            changes++;
        }

        // Every other key waits until the question is answered; Esc keeps the downloads.
        private void QuestionKey(Key key, FocusCommand command)
        {
            if (command == FocusCommand.Activate && panelCursor == 0) KeepDownloads();
            else if (command == FocusCommand.Activate)
            {
                CancelAll();
                LeaveDownloads();
            }
            else if (command is FocusCommand.NextStop or FocusCommand.PreviousStop) panelCursor = 1 - panelCursor;
            else if (key is Key.Left or Key.Up) panelCursor = 0;
            else if (key is Key.Right or Key.Down) panelCursor = 1;
            changes++;
        }

        // By key: the focus is on the button that asked, as far as it is still there.
        private void KeepDownloads()
        {
            MenuClick.Ask();
            panel = GetMapsPanel.None;
            focus = GetMapsFocus.QueueHeader;
            focusIndex = 1;
            changes++;
        }

        private void CancelAll()
        {
            MenuClick.Ask();
            panel = GetMapsPanel.None;
            // Chosen maps that a press is still adding would come after the others have gone.
            pending.Clear();
            settling = true;
            downloads.CancelAll();
            changes++;
        }

        private void DismissFinished()
        {
            foreach (var job in queue)
            {
                if (job.Finished) dismissed += Math.Max(0L, job.Item.TotalBytes);
            }
            settling = true;
            downloads.ClearFinished();
        }

        private bool WheelDownloads(float notches, System.Numerics.Vector2 at)
        {
            foreach (var hit in drawn.Hits)
            {
                if (hit.Kind != GetMapsHitKind.QueueArea || !hit.Rect.Contains(at)) continue;
                if (hit.Index == 0) queueScroll -= notches * QueueNotch;
                else finishedScroll -= notches * QueueNotch;
                UpdateScroll();
                changes++;
                return true;
            }
            // Between the lists the wheel moves nothing, least of all the maps behind the player's back.
            return side == GetMapsSide.Downloads && !IsUnavailable && GetMapsView.SidePanel.Contains(at);
        }

        // The pictures of the downloads in view.
        private void ListDownloadCovers()
        {
            if (side != GetMapsSide.Downloads) return;
            var layout = Layout;
            Want(list.Open, queueScroll, layout.Open);
            if (FinishedShown) Want(list.Finished, finishedScroll, layout.Finished);

            void Want(IReadOnlyList<DownloadRow> rows, float scroll, RectangleF area)
            {
                for (int i = DownloadList.FirstVisible(rows, scroll); i < rows.Count && rows[i].Top < scroll + area.Height; i++)
                {
                    if (!rows[i].IsHeading && queue[rows[i].Place].Cover is { } hash) wantedCovers.Add(hash);
                }
            }
        }
    }
}
