using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRT.Localization;
using OpenRT.MapDownloads;

namespace OpenRT.UI.Screens
{
    /// <summary>What the column at the right of the page shows, in the order of its tabs.</summary>
    public enum GetMapsSide
    {
        Map,
        Downloads
    }

    /// <summary>The groups of the list of downloads, from the top.</summary>
    public enum DownloadGroup
    {
        Running,
        Waiting,
        Failed,

        /// <summary>Folded into one line under the others.</summary>
        Finished
    }

    /// <summary>A button of a download, in their order from the left.</summary>
    public enum DownloadButton
    {
        /// <summary>Downloads it next.</summary>
        First,

        /// <summary>Pause, resume, try again or play.</summary>
        Main,
        Cancel
    }

    /// <summary>A line of the list: a download, or the heading of a group.</summary>
    /// <param name="Place">The place of the download in the queue; -1 for a heading.</param>
    /// <param name="Number">The number of its map; 0 for a heading.</param>
    /// <param name="Top">How far down the list it begins.</param>
    public readonly record struct DownloadRow(DownloadGroup Group, int Place, long Number, float Top, float Height)
    {
        public bool IsHeading => Place < 0;
    }

    /// <summary>
    /// The downloads as the page lists them: the running ones, those that wait, the failed ones and the finished ones, each
    /// group in the order of the queue. While the player is at the list it is kept (<see cref="Kept"/>), so that nothing moves
    /// under the pointer. Made anew when a download changes its group or its place, and not for its progress.
    /// </summary>
    public sealed class DownloadList
    {
        public const float RunningHeight = 60f, FailedHeight = 52f, SmallHeight = 42f, FinishedHeight = 44f, HeadingHeight = 34f;

        public static readonly DownloadList Empty = Sorted(Array.Empty<MapJob>(), new Dictionary<long, int>());

        // The numbers of the maps in each group.
        private readonly List<long>[] groups;
        // Those a used up day refused, whose heading says so: they need no line for the reason.
        private readonly HashSet<long> refused;

        private DownloadList(List<long>[] groups, HashSet<long> refused, bool hasTools, IReadOnlyList<MapJob> queue,
            IReadOnlyDictionary<long, int> places)
        {
            this.groups = groups;
            this.refused = refused;
            HasTools = hasTools;

            int waiting = 0, failed = 0;
            bool active = false, all = true;
            for (int i = 0; i < queue.Count; i++)
            {
                active |= queue[i].Active;
                if (FirstInLine == 0 && queue[i].Waits) FirstInLine = queue[i].Item.Number;
            }
            foreach (long number in groups[(int)DownloadGroup.Waiting])
            {
                if (queue[places[number]].Waits) waiting++;
            }
            foreach (long number in groups[(int)DownloadGroup.Failed])
            {
                var job = queue[places[number]];
                if (!job.Failed) continue;
                failed++;
                all &= job.Refused;
            }
            AllRefused = failed > 0 && all;
            CanRetryAll = failed > 1 && active;
            WaitingCount = waiting > 0 ? waiting.ToString("N0", CultureInfo.InvariantCulture) : null;
            FailedCount = failed > 0 ? failed.ToString("N0", CultureInfo.InvariantCulture) : null;

            var rows = new List<DownloadRow>();
            var headings = new List<(DownloadRow, float)>();
            float top = 0f;
            for (var group = DownloadGroup.Running; group <= DownloadGroup.Failed; group++)
            {
                var numbers = groups[(int)group];
                if (numbers.Count == 0) continue;
                // One download that waits, with nothing else in the list, needs no heading.
                bool headed = group == DownloadGroup.Failed
                    || (group == DownloadGroup.Waiting && (numbers.Count > 1 || rows.Count > 0 || groups[(int)DownloadGroup.Failed].Count > 0));
                var heading = new DownloadRow(group, -1, 0, top, HeadingHeight);
                if (headed)
                {
                    rows.Add(heading);
                    top += HeadingHeight;
                }
                foreach (long number in numbers)
                {
                    float height = group == DownloadGroup.Running ? RunningHeight
                        : group == DownloadGroup.Failed && !refused.Contains(number) ? FailedHeight : SmallHeight;
                    rows.Add(new DownloadRow(group, places[number], number, top, height));
                    top += height;
                }
                if (headed) headings.Add((heading, top));
            }
            Open = rows;
            Headings = headings;
            OpenHeight = top;
            Finished = groups[(int)DownloadGroup.Finished]
                .Select((number, at) => new DownloadRow(DownloadGroup.Finished, places[number], number, at * FinishedHeight, FinishedHeight)).ToList();
        }

        /// <summary>The headings and the downloads that are not finished, and those that have finished since the player came to the list.</summary>
        public IReadOnlyList<DownloadRow> Open { get; }

        /// <summary>The headings of <see cref="Open"/>, each with where its group ends.</summary>
        public IReadOnlyList<(DownloadRow Row, float End)> Headings { get; }

        public float OpenHeight { get; }

        /// <summary>The downloads folded into one line, which lie in a list of their own.</summary>
        public IReadOnlyList<DownloadRow> Finished { get; }

        /// <summary>Whether the line with the whole size and the buttons for all downloads stands over the list.</summary>
        public bool HasTools { get; }

        /// <summary>The first of those that wait or are paused; 0 when none does.</summary>
        public long FirstInLine { get; }

        /// <summary>Whether every failed download was refused because the downloads of the day were used up.</summary>
        public bool AllRefused { get; }

        /// <summary>Whether the heading of the failed downloads has a button that tries all of them again.</summary>
        public bool CanRetryAll { get; }

        /// <summary>How many still wait; null when none of those on the lines below the heading does.</summary>
        public string? WaitingCount { get; }

        /// <summary>How many have still failed; null when all of those on the lines below the heading are being tried again.</summary>
        public string? FailedCount { get; }

        public static DownloadGroup GroupOf(DownloadState state) => state switch
        {
            DownloadState.Queued or DownloadState.Paused => DownloadGroup.Waiting,
            DownloadState.Failed => DownloadGroup.Failed,
            DownloadState.Done => DownloadGroup.Finished,
            _ => DownloadGroup.Running
        };

        /// <summary>The list in its own order.</summary>
        /// <param name="places">The place of each download in <paramref name="queue"/>, by the number of its map.</param>
        public static DownloadList Sorted(IReadOnlyList<MapJob> queue, IReadOnlyDictionary<long, int> places)
        {
            var groups = NewGroups();
            foreach (var job in queue) groups[(int)GroupOf(job.Item.State)].Add(job.Item.Number);
            var refused = queue.Where(job => job.Refused).Select(job => job.Item.Number).ToHashSet();
            return new DownloadList(groups, refused, NeedsTools(queue), queue, places);
        }

        // One download alone has its buttons and its size on its own line, and so has a failed one that is the last left.
        private static bool NeedsTools(IReadOnlyList<MapJob> queue) =>
            queue.Count > 1 && (queue.Any(job => job.Active) || queue.Count(job => job.Failed) > 1);

        /// <summary>
        /// The same list with what has become of its downloads: each keeps its line, also one that has started, failed or
        /// finished since. Only those that wait change places with each other when their order did, and what has left the queue
        /// is gone. New ones come last among those that wait, or last among those that run while no other line is below them.
        /// A list without a download has no lines to keep.
        /// </summary>
        public DownloadList Kept(IReadOnlyList<MapJob> queue, IReadOnlyDictionary<long, int> places)
        {
            if (Open.Count == 0 && Finished.Count == 0) return Sorted(queue, places);
            var next = NewGroups();
            for (int i = 0; i < groups.Length; i++) next[i].AddRange(groups[i].Where(places.ContainsKey));

            var waiting = next[(int)DownloadGroup.Waiting];
            var lines = Enumerable.Range(0, waiting.Count).Where(i => queue[places[waiting[i]]].Waits).ToList();
            var inOrder = lines.Select(i => waiting[i]).OrderBy(number => places[number]).ToList();
            for (int i = 0; i < lines.Count; i++) waiting[lines[i]] = inOrder[i];

            var known = next.SelectMany(numbers => numbers).ToHashSet();
            bool more = false;
            foreach (var job in queue)
            {
                if (known.Contains(job.Item.Number)) continue;
                more = true;
                bool runs = GroupOf(job.Item.State) == DownloadGroup.Running && waiting.Count == 0 && next[(int)DownloadGroup.Failed].Count == 0;
                next[(int)(job.Finished ? DownloadGroup.Finished : runs ? DownloadGroup.Running : DownloadGroup.Waiting)].Add(job.Item.Number);
            }
            return new DownloadList(next, refused, HasTools || (more && NeedsTools(queue)), queue, places);
        }

        /// <summary>The first of these lines, from the top, that ends below this scroll; their count when none does.</summary>
        public static int FirstVisible(IReadOnlyList<DownloadRow> rows, float scroll)
        {
            int low = 0, high = rows.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (rows[middle].Top + rows[middle].Height <= scroll) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        private static List<long>[] NewGroups() => new List<long>[] { new(), new(), new(), new() };

        /// <summary>
        /// Whether the finished downloads can be shown and hidden. With nothing else in the list they are always there, and those
        /// that still have their line among the others are not folded.
        /// </summary>
        public bool FoldsFinished => Open.Count > 0 && Finished.Count > 0;

        /// <summary>Whether the finished downloads are listed: when the player asked for it, and when there is nothing else.</summary>
        public bool ShowsFinished(bool asked) => Finished.Count > 0 && (asked || Open.Count == 0);

        public bool HasHeading(DownloadGroup group)
        {
            for (int i = 0; i < Headings.Count; i++)
            {
                if (Headings[i].Row.Group == group) return true;
            }
            return false;
        }

        /// <summary>The line of a map's download; null when the list has none.</summary>
        public DownloadRow? RowOf(long number)
        {
            if (number == 0) return null;
            for (int i = 0; i < Open.Count; i++)
            {
                if (Open[i].Number == number) return Open[i];
            }
            for (int i = 0; i < Finished.Count; i++)
            {
                if (Finished[i].Number == number) return Finished[i];
            }
            return null;
        }

        /// <summary>
        /// The lines with a button, from the top, by the number of the map; 0 stands for the heading of the failed downloads
        /// while it has one.
        /// </summary>
        public List<long> LinesWithButtons(bool finished)
        {
            var lines = new List<long>(Open.Count);
            foreach (var row in Open)
            {
                if (!row.IsHeading || (row.Group == DownloadGroup.Failed && CanRetryAll)) lines.Add(row.Number);
            }
            if (finished) lines.AddRange(Finished.Select(row => row.Number));
            return lines;
        }

        /// <summary>Whether a download has this button in its line.</summary>
        public bool Offers(DownloadRow row, MapJob job, DownloadButton button) => button switch
        {
            DownloadButton.First => job.Waits && row.Group == DownloadGroup.Waiting && row.Number != FirstInLine,
            // One that is being put into the library can only be cancelled.
            DownloadButton.Main => job.Item.State is not DownloadState.Installing,
            _ => !job.Finished
        };

        /// <summary>
        /// The button itself where the download has it, else the main one. That one does nothing while the map is put into the
        /// library, so that a press meant for "Pause" never cancels what has just arrived.
        /// </summary>
        public DownloadButton Nearest(DownloadRow row, MapJob job, DownloadButton button) =>
            Offers(row, job, button) ? button : DownloadButton.Main;
    }

    /// <summary>How far the downloads are together.</summary>
    public sealed record DownloadSummary
    {
        public static readonly DownloadSummary None = new();

        /// <summary>How many are neither finished nor failed.</summary>
        public int Active { get; init; }

        public int Failed { get; init; }
        public int Finished { get; init; }
        public int Unfinished => Active + Failed;
        public bool AllPaused { get; init; }

        /// <summary>Whether one waits for the connection.</summary>
        public bool Offline { get; init; }

        /// <summary>Whether one receives files now.</summary>
        public bool Receives { get; init; }

        /// <summary>Whether nothing goes on: none receives files or is put into the library.</summary>
        public bool Still { get; init; } = true;

        /// <summary>How much of all bytes has arrived, from 0 to 1.</summary>
        public float Share { get; init; }

        /// <summary>The bytes still to come of the downloads that are not paused.</summary>
        public long Rest { get; init; }

        /// <summary>How many are left, or what holds them; null when neither can be said.</summary>
        public TextBuilt<string>? State { get; init; }

        public TextBuilt<string>? FailedLine { get; init; }
        public TextBuilt<string>? FinishedLine { get; init; }

        /// <summary>How much has arrived of how much.</summary>
        public TextBuilt<string>? Total { get; init; }

        /// <param name="dismissed">The bytes of finished downloads that the player has taken off the list, which still count.</param>
        public static DownloadSummary Of(IReadOnlyList<MapJob> queue, long dismissed = 0)
        {
            int active = 0, failed = 0, finished = 0, paused = 0;
            bool offline = false, receives = false, still = true;
            long received = dismissed, total = dismissed, rest = 0;
            for (int i = 0; i < queue.Count; i++)
            {
                var job = queue[i];
                if (job.Failed)
                {
                    failed++;
                    continue;
                }
                if (job.Finished) finished++;
                else active++;
                if (job.Paused) paused++;
                offline |= job.Item.State is DownloadState.Waiting { Reason: WaitReason.Connection };
                receives |= job.Item.State is DownloadState.Downloading;
                still &= job.Item.State is not (DownloadState.Downloading or DownloadState.Installing);
                long size = Math.Max(0L, job.Item.TotalBytes), got = Math.Clamp(job.Item.ReceivedBytes, 0L, size);
                received += got;
                total += size;
                if (job.Active && !job.Paused) rest += size - got;
            }
            bool allPaused = active > 0 && paused == active;
            return new DownloadSummary
            {
                Active = active,
                Failed = failed,
                Finished = finished,
                AllPaused = allPaused,
                Offline = offline,
                Receives = receives,
                Still = still,
                Share = total > 0 ? (float)((double)received / total) : 0f,
                Rest = rest,
                State = active > 0 ? new TextBuilt<string>(() => StateOf(active, offline, allPaused))
                    : failed == 0 && finished > 0 ? new TextBuilt<string>(() => Texts.GetMaps.DownloadsDoneCount(finished)) : null,
                FailedLine = failed > 0 ? new TextBuilt<string>(() => Texts.GetMaps.DownloadsFailedCount(failed)) : null,
                FinishedLine = finished > 0 ? new TextBuilt<string>(() => Texts.GetMaps.DownloadsDoneCount(finished)) : null,
                Total = active > 0
                    ? new TextBuilt<string>(() => Texts.GetMaps.DownloadProgress(MapCard.SizeOf(received), MapCard.SizeOf(total))) : null
            };
        }

        private static string StateOf(int active, bool offline, bool allPaused)
        {
            string left = Texts.GetMaps.DownloadsLeft(active);
            return offline ? $"{Texts.GetMaps.DownloadOffline()} · {left}"
                : allPaused ? $"{Texts.GetMaps.DownloadPaused()} · {left}"
                : left;
        }
    }

    /// <summary>
    /// How long the downloads still take at the speed of the last seconds. It says nothing until that has been measured for a
    /// while, nor while nothing arrives.
    /// </summary>
    internal sealed class DownloadPace
    {
        private const double SampleMs = 1_000.0, LeastMs = 10_000.0, LongestMs = 30_000.0;
        // A longer time would only be a guess.
        private const double MostMinutes = 999.0;

        private readonly Queue<(double AtMs, long Arrived)> samples = new();
        private double sampledMs;

        /// <summary>The whole minutes left, at least one; null while that cannot be told.</summary>
        public int? Minutes { get; private set; }

        /// <summary>Forgets what was measured.</summary>
        public void Reset()
        {
            samples.Clear();
            Minutes = null;
        }

        /// <summary>Measures again where a second has passed; whether <see cref="Minutes"/> has changed.</summary>
        /// <param name="runs">Whether files are received and none waits for the connection.</param>
        /// <param name="arrived">How many bytes have arrived so far, counted from anywhere.</param>
        /// <param name="rest">How many are still to come.</param>
        public bool Measure(double nowMs, bool runs, long arrived, long rest)
        {
            var before = Minutes;
            if (!runs)
            {
                Reset();
                return before != null;
            }
            if (samples.Count > 0 && nowMs - sampledMs < SampleMs) return false;
            sampledMs = nowMs;
            samples.Enqueue((nowMs, arrived));
            while (nowMs - samples.Peek().AtMs > LongestMs) samples.Dequeue();
            var first = samples.Peek();
            double span = nowMs - first.AtMs;
            long got = arrived - first.Arrived;
            double minutes = span < LeastMs || got <= 0 ? double.PositiveInfinity : Math.Round(rest / (got / span) / 60_000.0);
            Minutes = minutes > MostMinutes ? null : Math.Max(1, (int)minutes);
            return Minutes != before;
        }
    }
}
