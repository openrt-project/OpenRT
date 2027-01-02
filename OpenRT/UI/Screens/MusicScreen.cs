using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.UI.Screens
{
    /// <summary>The controls of the music screen the keyboard focus moves between, in Tab order.</summary>
    public enum MusicFocus
    {
        Rail,
        Sets,
        Search,
        Sort,
        ShuffleAll,
        List,
        PlayMap,
        Like,
        Seek,
        Shuffle,
        Previous,
        PlayPause,
        Next,
        Repeat,
        Speed,
        Mute,
        Volume,
        Clear,
        Queue,
        Import
    }

    /// <summary>What the music screen needs from the game around it.</summary>
    public sealed class MusicScreenEnvironment
    {
        public required MusicPlayer Player { get; init; }

        /// <summary>Whether the library is still being read.</summary>
        public Func<bool> LibraryLoading { get; init; } = () => false;

        public Func<float> Volume { get; init; } = () => 1f;
        public Action<float> SetVolume { get; init; } = _ => { };
        public Func<bool> Muted { get; init; } = () => false;
        public Action ToggleMute { get; init; } = () => { };
        public Func<SongSelectUserPill?> UserPill { get; init; } = () => null;
        public Func<MenuRailStyle> RailStyle { get; init; } = () => MenuRailStyle.IconsAndLabels;

        /// <summary>Opens what the rail entry at this position leads to.</summary>
        public Action<int> OpenRail { get; init; } = _ => { };

        public Action OpenProfile { get; init; } = () => { };
        public Action Import { get; init; } = () => { };

        /// <summary>Selects a difficulty of the song in song select, leaving the music screen.</summary>
        public Action<MusicSong> PlayMap { get; init; } = _ => { };

        /// <summary>Up next was cleared; the argument brings it back.</summary>
        public Action<Action> Cleared { get; init; } = _ => { };

        /// <summary>The cleared songs were brought back from the keyboard.</summary>
        public Action Restored { get; init; } = () => { };

        public Action Closed { get; init; } = () => { };
        public Action<Action> Background { get; init; } = work => Task.Run(work);
    }

    /// <summary>
    /// The music screen: the state of its list, focus and pointer, and its input, all on the update thread. Each tick
    /// <see cref="Publish"/> hands the draw thread a whole snapshot, so drawing reads nothing that changes under it.
    /// </summary>
    public sealed class MusicScreen
    {
        private const float DragThreshold = 6f;
        private const double SeekStepMs = 5000.0;
        private const float VolumeStep = 0.05f;

        // A queued song held this close to an end of Up next, or past it, scrolls the list at this pace.
        private const float EdgeScrollMargin = 20f;
        private const float EdgeScrollRowsPerSecond = 8f;
        // A longer tick (the game was stalled) does not scroll as far as it lasted.
        private const long MaxScrollTickMs = 100;

        private static readonly MusicFocus[] Stops = Enum.GetValues<MusicFocus>();

        private sealed record Snapshot(MusicViewModel Model, ShownRows? Listed, long[] QueueEntries, MusicFocus Focus, int Row,
            int Column, int QueueRow, int QueueColumn, int RailEntry, MusicSet Set, Vector2? Hover, double? DragSeek);

        // A frame as drawn: a click acts on the songs that were seen, whatever has changed since.
        private sealed record DrawnFrame(IReadOnlyList<MusicHit> Hits, Snapshot? Shot);

        private static readonly DrawnFrame NothingDrawn = new(Array.Empty<MusicHit>(), null);

        private readonly record struct Shown(MusicSongList Library, MusicSet Set, MusicSort? Sort, string Query, int Activity);

        private sealed record ShownRows(Shown For, IReadOnlyList<MusicSong> Rows);

        /// <summary>Everything a snapshot is made from, compared without building one.</summary>
        private readonly record struct Stamp(
            (int Player, MusicLibraryState Library, ShownRows? Rows, float[]? Density, float Volume, bool Muted, bool OutputMissing, MenuRailStyle Rail) Game,
            (MusicSet Set, MusicSort? Sort, string Query, MusicFocus Focus, int Row, int Column, int QueueRow) List,
            (int QueueColumn, int RailEntry, int NamedRailEntry, float ListScroll, float QueueScroll, Vector2? Hover, double? DragSeek, (int From, int To) Drag) Pointer,
            long Clock);

        private const long PillRefreshMs = 500;

        private readonly MusicScreenEnvironment environment;
        private readonly MusicPlayer player;
        private readonly MusicView view = new();
        private readonly NoteDensityCache densities = new();
        private readonly object sync = new();

        private bool isOpen;
        private MusicSet set;
        private MusicSort? sort;
        private string query = "";
        private MusicFocus focus = MusicFocus.List;
        private int row;
        private int column;
        private int queueRow;
        // The queued song the keyboard focus is on, so that the focus stays on it while others leave or join.
        private long queueEntry;
        private int queueColumn;
        private int railEntry;
        private float listScroll;
        private float queueScroll;
        private bool revealCurrent;
        private Vector2? hover;
        private Vector2 pressedAt;
        // The queued song a press holds, or 0.
        private long dragEntry;
        private bool dragging;
        private double? dragSeek;
        // The song whose seek bar is held.
        private string? seekKey;
        private bool dragVolume;
        private long publishedAtMs;
        // What Enter or Shuffle all asked of a list that was still being made.
        private (MusicSet Set, MusicSort? Sort, string Query, Action Run)? asked;

        private Shown? wanted;
        private ShownRows? shown;
        private ShownRows? arrived;
        // How long the songs of the summarised library last together, in seconds; summed in double so extreme
        // chart lengths cannot overflow TimeSpan. The summary's words are chosen as the model is built.
        private double songsLengthSeconds;
        private MusicSongList? summarised;
        private string[] upNext = Array.Empty<string>();
        private long[] upNextEntries = Array.Empty<long>();
        private int upNextVersion = -1;
        private HashSet<string> liked = new(StringComparer.Ordinal);
        private int likedVersion = -1;
        private (string Key, BeatmapSet Set, long Length)? densityFor;
        private Task<float[]>? densityTask;
        private float[]? density;

        private volatile Snapshot? published;
        private volatile DrawnFrame drawn = NothingDrawn;
        private double position;
        private Stamp publishedStamp;

        public MusicScreen(MusicScreenEnvironment environment)
        {
            this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
            player = environment.Player;
        }

        public bool IsOpen => System.Threading.Volatile.Read(ref isOpen);

        public FocusVisibility Visibility { get; set; } = new();
        public float SmallestTextSize { get; private set; } = float.MaxValue;

        public MusicFocus Focus => focus;
        public MusicSet Set => set;
        public string Query => query;
        public int SelectedRow => row;
        public int SelectedColumn => column;
        public int SelectedQueueRow => queueRow;

        /// <summary>The songs listed now, in order.</summary>
        public IReadOnlyList<MusicSong> Rows => shown?.Rows ?? Array.Empty<MusicSong>();

        /// <summary>How often the list has been made, which a tick without changes must not do again.</summary>
        public int RowBuilds { get; private set; }

        /// <summary>What the last drawn frame can be clicked on.</summary>
        public IReadOnlyList<MusicHit> Hits => drawn.Hits;

        public void Open()
        {
            hover = null;
            CancelPointer();
            focus = MusicFocus.List;
            column = 0;
            queueColumn = 0;
            revealCurrent = true;
            lock (sync) wanted = null;
            asked = null;
            drawn = NothingDrawn;
            published = null;
            System.Threading.Volatile.Write(ref isOpen, true);
            player.RefreshPlays();
            Publish();
        }

        public void Close()
        {
            if (!IsOpen) return;
            System.Threading.Volatile.Write(ref isOpen, false);
            CancelPointer();
            asked = null;
            environment.Closed();
        }

        // ---------------------------------------------------------------- publishing

        /// <summary>Brings the list up to date and hands the draw thread the screen as it is now (update thread, each tick).</summary>
        public void Publish()
        {
            if (!IsOpen) return;
            var library = player.Library;
            bool loading = library == null || environment.LibraryLoading() && library.Songs.Count == 0;
            var state = loading ? MusicLibraryState.Loading : library!.Songs.Count == 0 ? MusicLibraryState.Empty : MusicLibraryState.Ready;
            UpdateRows(library);
            RunAsked();
            UpdateDensity();
            FollowQueue();
            // A song that ended under a held seek bar is not the one the bar was held for.
            if (dragSeek != null && player.CurrentKey != seekKey) dragSeek = null;
            long now = Environment.TickCount64;
            ScrollAtEdge(Math.Clamp(now - publishedAtMs, 0, MaxScrollTickMs));
            publishedAtMs = now;
            if (revealCurrent && ListIsCurrent)
            {
                revealCurrent = false;
                int at = IndexOf(Rows, player.CurrentKey);
                row = Math.Max(0, at);
                listScroll = Math.Clamp(row * MusicView.RowPitch - (MusicView.ListArea.Height - MusicView.RowPitch) / 2f, 0f, MusicView.MaxListScroll(Rows.Count));
            }
            Clamp();
            System.Threading.Volatile.Write(ref position, player.PositionMs);

            // A tick that changes nothing shown builds nothing. The player's version counts its changes, not those of the sound
            // output; the clock is here for the player's pill, whose rating arrives from a worker.
            var stamp = new Stamp(
                (player.Version, state, shown, density, environment.Volume(), environment.Muted(), player.OutputMissing, environment.RailStyle()),
                (set, sort, query, focus, row, column, queueRow),
                (queueColumn, railEntry, NamedRailEntry(), listScroll, queueScroll, hover, dragSeek, Drag()),
                now / PillRefreshMs);
            if (published != null && stamp == publishedStamp) return;
            publishedStamp = stamp;

            if (player.QueueVersion != upNextVersion)
            {
                upNextVersion = player.QueueVersion;
                upNext = player.Queue.UpNext.ToArray();
                upNextEntries = new long[upNext.Length];
                for (int i = 0; i < upNextEntries.Length; i++) upNextEntries[i] = player.Queue.EntryId(i);
            }
            if (player.ActivityVersion != likedVersion)
            {
                likedVersion = player.ActivityVersion;
                liked = new HashSet<string>(player.Activity().Songs.Values.Where(s => s.Liked).Select(s => s.Key), StringComparer.Ordinal);
            }
            if (!ReferenceEquals(library, summarised))
            {
                summarised = library;
                songsLengthSeconds = 0.0;
                if (library != null)
                {
                    foreach (var song in library.Songs)
                    {
                        if (song.Length > TimeSpan.Zero) songsLengthSeconds += song.Length.TotalSeconds;
                    }
                }
            }

            var model = new MusicViewModel
            {
                Library = state,
                Summary = library == null ? "" : SummaryOf(library.Songs.Count, songsLengthSeconds),
                Set = set,
                SortLabel = SortLabel(),
                Query = query,
                Rows = Rows,
                Listing = !ListIsCurrent,
                SongsLeftOut = library?.LeftOutSongs == true,
                ListScroll = listScroll,
                Now = NowView(),
                Liked = liked,
                Broken = BrokenInView(),
                UpNext = upNext,
                Find = library == null ? static _ => null : library.Find,
                QueueScroll = queueScroll,
                DragFrom = Drag().From,
                DragTo = Drag().To,
                Shuffle = player.Queue.Shuffle,
                Repeat = player.Queue.Repeat,
                ListEnds = upNext.Length == 0 && player.Queue.ListEndsHere,
                Speed = player.Speed,
                Volume = environment.Volume(),
                Muted = environment.Muted(),
                UserPill = environment.UserPill(),
                RailStyle = environment.RailStyle(),
                RailTooltip = NamedRailEntry()
            };
            published = new Snapshot(model, shown, upNextEntries, focus, row, column, queueRow, queueColumn, railEntry, set, hover, dragSeek);
        }

        private static string SummaryOf(int songs, double totalSeconds)
        {
            double clampedSeconds = double.IsFinite(totalSeconds) && totalSeconds > 0.0 ? totalSeconds : 0.0;
            double totalHours = clampedSeconds / 3600.0;
            if (totalHours >= 1.5)
            {
                int hours = (int)Math.Clamp(Math.Round(totalHours), 1.0, int.MaxValue);
                return Texts.Music.SongsTotalHours(songs, hours);
            }

            int minutes = (int)Math.Clamp(Math.Round(clampedSeconds / 60.0), 1.0, 90.0);
            return Texts.Music.SongsTotalMinutes(songs, minutes);
        }

        private void UpdateRows(MusicSongList? library)
        {
            if (library == null)
            {
                shown = null;
                lock (sync)
                {
                    wanted = null;
                    arrived = null;
                }
                return;
            }

            // Likes and plays change the liked and played lists and a search of them, not the whole library by title.
            var key = new Shown(library, set, sort, query, set == MusicSet.AllSongs ? 0 : player.ActivityVersion);
            TakeArrived();
            if (key == wanted) return;
            // Written under the lock the workers take, so that only the rows of the newest request are ever stored.
            lock (sync)
            {
                wanted = key;
                arrived = null;
            }
            RowBuilds++;
            var activity = player.Activity();
            if (key.Set == MusicSet.AllSongs && key.Query.Length == 0 && key.Sort is null or MusicSort.Title)
            {
                Show(new ShownRows(key, library.Songs));
                return;
            }
            // The rows shown before stay until these arrive; a click on one of them names its song.
            Request(key, activity);
            // Work that ran in place is shown in this same tick.
            TakeArrived();
        }

        // Apart from UpdateRows, so that the ticks which ask for nothing do not allocate what the worker's lambda captures.
        private void Request(Shown key, MusicActivity activity) => environment.Background(() =>
        {
            var rows = key.Library.Show(key.Set, key.Sort, key.Query, activity);
            lock (sync)
            {
                if (wanted == key) arrived = new ShownRows(key, rows);
            }
        });

        private void TakeArrived()
        {
            ShownRows? next;
            lock (sync)
            {
                next = arrived;
                arrived = null;
            }
            if (next != null) Show(next);
        }

        // When the same listing is made again (an import, a counted listen), the selection stays on its song.
        private void Show(ShownRows next)
        {
            var before = shown;
            shown = next;
            if (before == null || row >= before.Rows.Count) return;
            if ((before.For.Set, before.For.Sort, before.For.Query) != (next.For.Set, next.For.Sort, next.For.Query)) return;
            int at = IndexOf(next.Rows, before.Rows[row].Key);
            if (at < 0) return;
            listScroll += (at - row) * MusicView.RowPitch;
            row = at;
        }

        // Whether the rows shown are those of the set, sort and search chosen now.
        private bool ListIsCurrent => shown is { } listed && listed.For.Set == set && listed.For.Sort == sort && listed.For.Query == query;

        // Enter and Shuffle all act on the list that was asked for, not on the one still shown while it is made.
        private void OnceListed(Action action)
        {
            asked = null;
            if (ListIsCurrent)
            {
                action();
                return;
            }
            // The press is over by the time the list is there, so it clicks for being taken.
            MenuClick.Ask();
            asked = (set, sort, query, action);
        }

        private void RunAsked()
        {
            if (asked is not { } waiting) return;
            bool stillAsked = waiting.Set == set && waiting.Sort == sort && waiting.Query == query;
            if (stillAsked && !ListIsCurrent) return;
            asked = null;
            if (stillAsked) waiting.Run();
        }

        private void UpdateDensity()
        {
            (string, BeatmapSet, long)? now = player.CurrentSong is { } song
                ? (song.Key, song.Set, ClampMilliseconds(player.LengthMs))
                : null;
            string songId = BeatmapSet.SongIdOf(player.CurrentSong?.Difficulty);
            if (now != densityFor)
            {
                // The same song at another length, as when the music's length replaces the chart's, keeps its bars until the
                // new ones are read.
                if (now?.Item1 != densityFor?.Key) density = null;
                densityFor = now;
                densityTask = densityFor is { } target
                    ? GetDensityAsync(target.Set, MusicView.DensityBars, target.Length, songId)
                    : null;
            }
            if (densityTask is { IsCompleted: true } done)
            {
                if (done.IsCompletedSuccessfully) density = done.Result;
                else Console.WriteLine($"[WARN] ERR_MUSIC_DENSITY_FAILED: {done.Exception?.GetBaseException().Message}");
                densityTask = null;
            }
        }

        private Task<float[]> GetDensityAsync(BeatmapSet set, int bars, long lengthMs, string songId)
        {
            if (NoteDensity.Densest(set, songId) == null)
                return Task.FromResult(new float[bars]);
            if (densities.TryGet(set, bars, lengthMs, songId) is { } cached)
                return Task.FromResult(cached);
            return Task.Run(() => densities.Get(set, bars, static d => RtmParser.ReadDetached(d)?.Notes, lengthMs, songId: songId));
        }

        private static long ClampMilliseconds(double ms)
        {
            if (!double.IsFinite(ms) || ms <= 0.0) return 0L;
            return ms >= long.MaxValue ? long.MaxValue : (long)ms;
        }

        private MusicNowView? NowView()
        {
            if (player.CurrentKey is not { } key) return null;
            string? warning = !player.CannotBeHeard ? null
                : player.OutputMissing ? Texts.Music.OutputMissing()
                : player.SkippingBroken ? Texts.Music.AudioUnreadableSkipping()
                : Texts.Music.AudioUnreadable();
            return new MusicNowView(key, player.Library?.Find(key), player.IsListening && player.IsPlaying,
                player.IsListening && player.Deck == MusicDeck.Loading, warning, player.LengthMs, density);
        }

        private IReadOnlySet<string> BrokenInView()
        {
            var broken = new HashSet<string>(StringComparer.Ordinal);
            var rows = Rows;
            var (first, count) = MusicView.VisibleRows(listScroll, rows.Count);
            for (int i = first; i < first + count; i++)
            {
                if (player.CannotPlay(rows[i].Key)) broken.Add(rows[i].Key);
            }
            int from = (int)(queueScroll / MusicView.QueuePitch);
            for (int i = Math.Max(0, from); i < Math.Min(upNext.Length, from + 10); i++)
            {
                if (player.CannotPlay(upNext[i])) broken.Add(upNext[i]);
            }
            return broken;
        }

        private static int IndexOf(IReadOnlyList<MusicSong> rows, string? key)
        {
            if (key == null) return -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Key == key) return i;
            }
            return -1;
        }

        private void Clamp()
        {
            row = Math.Clamp(row, 0, Math.Max(0, Rows.Count - 1));
            listScroll = Math.Clamp(listScroll, 0f, MusicView.MaxListScroll(Rows.Count));
            queueScroll = Math.Clamp(queueScroll, 0f, MusicView.MaxQueueScroll(player.Queue.UpNext.Count));
            if (!Offers(focus)) focus = player.Library is { Songs.Count: 0 } ? MusicFocus.Import : MusicFocus.List;
        }

        // ---------------------------------------------------------------- up next

        private void SelectQueued(int index)
        {
            queueRow = index;
            queueEntry = index >= 0 && index < player.Queue.UpNext.Count ? player.Queue.EntryId(index) : 0;
        }

        // The focus and a held press stay on their queued song while songs around it leave or join Up next.
        private void FollowQueue()
        {
            var queue = player.Queue;
            int at = queue.IndexOfEntry(queueEntry);
            // The focused song is gone, so the focus goes to what took its place.
            SelectQueued(at >= 0 ? at : Math.Clamp(queueRow, 0, Math.Max(0, queue.UpNext.Count - 1)));
            if (dragEntry != 0 && queue.IndexOfEntry(dragEntry) < 0)
            {
                dragEntry = 0;
                dragging = false;
            }
        }

        private void RemoveQueued(long entry)
        {
            int at = player.Queue.IndexOfEntry(entry);
            if (at < 0) return;
            MenuClick.Ask();
            player.RemoveAt(at);
            FollowQueue();
        }

        // Where the held song is and where it would land now: the list may have scrolled under a pointer that holds still.
        private (int From, int To) Drag() => dragging ? (player.Queue.IndexOfEntry(dragEntry), DragTarget()) : (-1, -1);

        private int DragTarget()
        {
            float y = hover?.Y ?? pressedAt.Y;
            int place = (int)((y - MusicView.QueueArea.Y + queueScroll) / MusicView.QueuePitch);
            return Math.Clamp(place, 0, Math.Max(0, player.Queue.UpNext.Count - 1));
        }

        private void ScrollAtEdge(long elapsedMs)
        {
            if (!dragging || hover is not { } at) return;
            var area = MusicView.QueueArea;
            int direction = at.Y < area.Y + EdgeScrollMargin ? -1 : at.Y > area.Bottom - EdgeScrollMargin ? 1 : 0;
            queueScroll += direction * EdgeScrollRowsPerSecond * MusicView.QueuePitch * elapsedMs / 1000f;
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws the last published snapshot (draw thread).</summary>
        public void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> theme, UiImageCache images, PreviewChart backdrop, SongArtLoader? art)
        {
            if (published is not { } snapshot) return;
            UiPainter.ResetTextSizeTracking();
            renderer.SetVirtualViewport(MusicView.Width, MusicView.Height);
            images.BeginFrame();
            art?.BeginFrame();
            var p = new UiPainter(renderer, theme(backdrop), images);
            double at = System.Threading.Volatile.Read(ref position);
            if (snapshot.DragSeek is double fraction && snapshot.Model.Now is { } now) at = fraction * now.LengthMs;
            if (art is { Synchronous: true }) art.Drain();
            var hits = view.Draw(p, snapshot.Model, at, backdrop.BackgroundPath, art);
            PaintLook(p, hits, snapshot, Visibility.Visible);
            SmallestTextSize = UiPainter.SmallestTextSize;
            drawn = new DrawnFrame(hits, snapshot);
        }

        // The part of the screen the focus is on; the index is -1 for a part there is one of.
        private static (MusicHitKind Kind, int Index)? FocusedPart(Snapshot s) => s.Focus switch
        {
            MusicFocus.Rail => (MusicHitKind.Rail, s.RailEntry),
            MusicFocus.Sets => (MusicHitKind.Set, (int)s.Set),
            MusicFocus.Search => (MusicHitKind.Search, -1),
            MusicFocus.Sort => (MusicHitKind.Sort, -1),
            MusicFocus.ShuffleAll => (MusicHitKind.ShuffleAll, -1),
            MusicFocus.List => (s.Column switch { 1 => MusicHitKind.RowLike, 2 => MusicHitKind.RowQueue, _ => MusicHitKind.Row }, s.Row),
            MusicFocus.PlayMap => (MusicHitKind.PlayMap, -1),
            MusicFocus.Like => (MusicHitKind.Like, -1),
            MusicFocus.Seek => (MusicHitKind.Seek, -1),
            MusicFocus.Shuffle => (MusicHitKind.Shuffle, -1),
            MusicFocus.Previous => (MusicHitKind.Previous, -1),
            MusicFocus.PlayPause => (MusicHitKind.PlayPause, -1),
            MusicFocus.Next => (MusicHitKind.Next, -1),
            MusicFocus.Repeat => (MusicHitKind.Repeat, -1),
            MusicFocus.Speed => (MusicHitKind.Speed, -1),
            MusicFocus.Mute => (MusicHitKind.Mute, -1),
            MusicFocus.Volume => (MusicHitKind.Volume, -1),
            MusicFocus.Clear => (MusicHitKind.Clear, -1),
            MusicFocus.Queue => (s.QueueColumn == 1 ? MusicHitKind.QueueRemove : MusicHitKind.QueueRow, s.QueueRow),
            MusicFocus.Import => (MusicHitKind.Import, -1),
            _ => null
        };

        // The hover wash and the focus ring, on the one part each. Only those two get a shape, so a frame allocates nothing
        // per control.
        private static void PaintLook(UiPainter p, IReadOnlyList<MusicHit> hits, Snapshot s, bool ringVisible)
        {
            var focused = FocusedPart(s);
            MusicHit? under = null, marked = null;
            foreach (var hit in hits)
            {
                if (hit.Kind is MusicHitKind.ListArea or MusicHitKind.QueueArea) continue;
                // Later hits lie over earlier ones.
                if (s.Hover is { } at && hit.Rect.Contains(at)) under = hit;
                if (marked == null && focused is { } part && hit.Kind == part.Kind && hit.Index == part.Index) marked = hit;
            }
            if (under is { } hovered) FocusLook.Hover(p, TargetOf(p, hovered));
            if (ringVisible && marked is { } ringed) FocusLook.Ring(p, TargetOf(p, ringed));
        }

        private static FocusTarget TargetOf(UiPainter p, MusicHit hit)
        {
            RectangleF? clip = hit.Kind is MusicHitKind.Row or MusicHitKind.RowLike or MusicHitKind.RowQueue ? MusicView.ListArea
                : hit.Kind is MusicHitKind.QueueRow or MusicHitKind.QueueRemove ? MusicView.QueueArea
                : null;
            float round = hit.Kind is MusicHitKind.Shuffle or MusicHitKind.Previous or MusicHitKind.PlayPause or MusicHitKind.Next
                or MusicHitKind.Repeat or MusicHitKind.Like or MusicHitKind.Mute ? hit.Rect.Height / 2f : Math.Min(10f, p.Skin.Shape.Radius);
            float lip = hit.Kind is MusicHitKind.Set or MusicHitKind.Sort or MusicHitKind.ShuffleAll or MusicHitKind.Speed ? p.PanelDepth(true) : 0f;
            return new FocusTarget(hit.Rect, round, lip, clip);
        }

        // ---------------------------------------------------------------- keyboard

        /// <summary>The stops Tab walks through, for what the screen shows now.</summary>
        public List<MusicFocus> FocusOrder() => Stops.Where(Offers).ToList();

        private bool Offers(MusicFocus stop)
        {
            if (stop == MusicFocus.Rail) return true;
            if (player.Library is not { } library) return false;
            if (library.Songs.Count == 0) return stop == MusicFocus.Import;
            return stop switch
            {
                MusicFocus.Import => false,
                MusicFocus.PlayMap or MusicFocus.Like => player.CurrentSong != null,
                // The box that says why the song is not heard stands where the seek bar was.
                MusicFocus.Seek => player.CurrentSong != null && !player.CannotBeHeard,
                MusicFocus.Clear or MusicFocus.Queue => player.Queue.UpNext.Count > 0,
                _ => true
            };
        }

        /// <summary>A key press; false for a key the screen has no use for, so that Esc can close it.</summary>
        public bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (!IsOpen) return false;
            bool control = modifiers.HasFlag(ModifierKeys.Control);
            if (key == Veldrid.Key.Escape)
            {
                // A held press is let go first.
                if (dragEntry != 0 || dragSeek != null || dragVolume)
                {
                    CancelPointer();
                    return true;
                }
                if (query.Length == 0) return false;
                SetQuery("");
                MenuClick.Ask();
                return true;
            }
            if (key == Veldrid.Key.Space)
            {
                // In the search box a space is text, which arrives on its own.
                if (focus != MusicFocus.Search)
                {
                    AskFor(MusicFocus.PlayPause);
                    player.TogglePlay();
                }
                return true;
            }
            if (key == Veldrid.Key.BackSpace)
            {
                if (query.Length > 0) SetQuery(control ? "" : query[..^1]);
                return true;
            }
            if (key == Veldrid.Key.Z && control)
            {
                // With no cleared queue to bring back, the key is left for another message's Undo.
                if (!player.UndoClear()) return false;
                environment.Restored();
                MenuClick.Ask();
                return true;
            }

            var command = FocusNavigator.Classify(key, modifiers);
            switch (command)
            {
                case FocusCommand.NextStop:
                    focus = FocusNavigator.Next(FocusOrder(), focus, 1);
                    return true;
                case FocusCommand.PreviousStop:
                    focus = FocusNavigator.Next(FocusOrder(), focus, -1);
                    return true;
                case FocusCommand.NextSection:
                case FocusCommand.PreviousSection:
                    var before = set;
                    StepSet(command == FocusCommand.NextSection ? 1 : -1);
                    MenuClick.AskIf(set != before);
                    return true;
                case FocusCommand.Activate:
                    Activate();
                    return true;
            }

            switch (key)
            {
                case Veldrid.Key.Left:
                    Across(-1);
                    return true;
                case Veldrid.Key.Right:
                    Across(1);
                    return true;
                case Veldrid.Key.Up:
                    Along(-1, control);
                    return true;
                case Veldrid.Key.Down:
                    Along(1, control);
                    return true;
                case Veldrid.Key.PageUp:
                    Along(-10, false);
                    return true;
                case Veldrid.Key.PageDown:
                    Along(10, false);
                    return true;
                case Veldrid.Key.Home:
                    Along(int.MinValue / 2, false);
                    return true;
                case Veldrid.Key.End:
                    Along(int.MaxValue / 2, false);
                    return true;
                case Veldrid.Key.Delete when focus == MusicFocus.Queue:
                    RemoveQueued(queueEntry);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>A typed character: it goes to the search box, from wherever the focus is.</summary>
        public void HandleText(char character)
        {
            if (!IsOpen || char.IsControl(character) || player.Library is not { Songs.Count: > 0 }) return;
            // A space elsewhere is the play button's.
            if (character == ' ' && focus != MusicFocus.Search) return;
            focus = MusicFocus.Search;
            SetQuery(query + character);
        }

        private void SetQuery(string next)
        {
            query = next;
            row = 0;
            listScroll = 0f;
        }

        public void SelectSet(MusicSet next)
        {
            if (next == set) return;
            set = next;
            sort = null;
            row = 0;
            column = 0;
            listScroll = 0f;
            if (set is MusicSet.RecentlyPlayed or MusicSet.MostPlayed) player.RefreshPlays();
        }

        private void StepSet(int direction) => SelectSet((MusicSet)Math.Clamp((int)set + direction, 0, MusicView.Sets.Count - 1));

        private bool SetHasOwnOrder => set is MusicSet.RecentlyPlayed or MusicSet.MostPlayed;

        private string SortLabel() => sort switch
        {
            MusicSort.Artist => Texts.Common.SongArtist(),
            MusicSort.Bpm => Texts.Common.SongTempo(),
            MusicSort.Length => Texts.Common.SongLength(),
            MusicSort.DateAdded => Texts.Music.OrderDateAdded(),
            MusicSort.Title => Texts.Common.SongTitle(),
            _ => set == MusicSet.RecentlyPlayed ? Texts.Music.OrderHeardRecently()
                : set == MusicSet.MostPlayed ? Texts.Music.OrderTimesHeard()
                : Texts.Common.SongTitle()
        };

        private void CycleSort()
        {
            var sorts = new List<MusicSort?> { MusicSort.Title, MusicSort.Artist, MusicSort.Bpm, MusicSort.Length, MusicSort.DateAdded };
            if (SetHasOwnOrder) sorts.Insert(0, null);
            var current = sort ?? (SetHasOwnOrder ? null : MusicSort.Title);
            sort = sorts[(sorts.IndexOf(current) + 1) % sorts.Count];
            row = 0;
            listScroll = 0f;
        }

        private void Across(int direction)
        {
            switch (focus)
            {
                case MusicFocus.Sets:
                    StepSet(direction);
                    break;
                case MusicFocus.List:
                    column = Math.Clamp(column + direction, 0, 2);
                    break;
                case MusicFocus.Queue:
                    queueColumn = Math.Clamp(queueColumn + direction, 0, 1);
                    break;
                case MusicFocus.Seek when player.LengthMs > 0.0:
                    player.Seek((player.PositionMs + direction * SeekStepMs) / player.LengthMs);
                    break;
                case MusicFocus.Speed:
                    player.StepSpeed(direction);
                    break;
                case MusicFocus.Volume:
                    SetVolume(environment.Volume() + direction * VolumeStep);
                    break;
            }
        }

        private void Along(int steps, bool move)
        {
            switch (focus)
            {
                case MusicFocus.Rail:
                    railEntry = (int)Math.Clamp((long)railEntry + steps, 0, MenuRail.Entries.Count - 1);
                    break;
                case MusicFocus.Search when steps > 0:
                    focus = MusicFocus.List;
                    break;
                case MusicFocus.List:
                    if (Rows.Count == 0) return;
                    row = (int)Math.Clamp((long)row + steps, 0, Rows.Count - 1);
                    listScroll = Reveal(listScroll, row, MusicView.RowPitch, MusicView.ListArea.Height);
                    break;
                case MusicFocus.Queue:
                    int count = player.Queue.UpNext.Count;
                    if (count == 0) return;
                    int from = player.Queue.IndexOfEntry(queueEntry);
                    if (from < 0) from = Math.Min(queueRow, count - 1);
                    int to = (int)Math.Clamp((long)from + steps, 0, count - 1);
                    if (move) player.Move(from, to);
                    SelectQueued(to);
                    queueScroll = Reveal(queueScroll, queueRow, MusicView.QueuePitch, MusicView.QueueArea.Height);
                    break;
                case MusicFocus.Volume:
                    SetVolume(environment.Volume() - Math.Sign(steps) * VolumeStep);
                    break;
            }
        }

        // A volume moved while muted is meant to be heard.
        private void SetVolume(float volume)
        {
            if (environment.Muted()) environment.ToggleMute();
            environment.SetVolume(Math.Clamp(volume, 0f, 1f));
        }

        private static float Reveal(float scroll, int index, float pitch, float height)
        {
            float top = index * pitch;
            if (top < scroll) return top;
            return top + pitch > scroll + height ? top + pitch - height : scroll;
        }

        // Asks for the click of the buttons that always have something to do, or do once there is music. What a press on any
        // other control finds to do shows only where it is done, and asks there.
        private void AskFor(MusicFocus pressed) => MenuClick.AskIf(pressed switch
        {
            MusicFocus.Sort or MusicFocus.Shuffle or MusicFocus.Repeat or MusicFocus.Speed => true,
            MusicFocus.Previous => player.CurrentSong != null,
            MusicFocus.PlayPause => player.CurrentSong != null || player.Queue.UpNext.Count > 0,
            _ => false
        });

        // Asked after the change, so that turning the sound back on is heard.
        private void ToggleMute()
        {
            environment.ToggleMute();
            MenuClick.Ask();
        }

        private void Activate()
        {
            AskFor(focus);
            switch (focus)
            {
                case MusicFocus.Rail:
                    environment.OpenRail(railEntry);
                    break;
                case MusicFocus.Search:
                    OnceListed(() => PlayRow(row));
                    break;
                case MusicFocus.Sort:
                    CycleSort();
                    break;
                case MusicFocus.ShuffleAll:
                    OnceListed(ShuffleAll);
                    break;
                case MusicFocus.List when column == 1:
                    OnceListed(() => LikeRow(row));
                    break;
                case MusicFocus.List when column == 2:
                    OnceListed(() => QueueRow(row));
                    break;
                case MusicFocus.List:
                    OnceListed(() => PlayRow(row));
                    break;
                case MusicFocus.PlayMap:
                    PlayMap();
                    break;
                case MusicFocus.Like:
                    LikeCurrent();
                    break;
                case MusicFocus.Shuffle:
                    player.ToggleShuffle();
                    break;
                case MusicFocus.Previous:
                    player.Previous();
                    break;
                case MusicFocus.PlayPause:
                    player.TogglePlay();
                    break;
                case MusicFocus.Next:
                    MenuClick.AskIf(player.Next());
                    break;
                case MusicFocus.Repeat:
                    player.CycleRepeat();
                    break;
                case MusicFocus.Speed:
                    player.StepSpeed(1, wrap: true);
                    break;
                case MusicFocus.Mute:
                    ToggleMute();
                    break;
                case MusicFocus.Clear:
                    ClearQueue();
                    break;
                case MusicFocus.Queue when queueColumn == 1:
                    RemoveQueued(queueEntry);
                    break;
                case MusicFocus.Queue:
                    PlayQueued(queueEntry);
                    break;
                case MusicFocus.Import:
                    environment.Import();
                    break;
            }
        }

        private void PlayRow(int index)
        {
            if (shown is { } listed && index >= 0 && index < listed.Rows.Count) Play(listed, listed.Rows[index].Key);
        }

        // Starts a song of the listed rows, which playback then goes on through.
        private void Play(ShownRows listed, string key)
        {
            if (player.Library?.Contains(key) != true) return;
            MenuClick.Ask();
            var source = new MusicSource(listed.For.Set, listed.For.Sort, listed.For.Query);
            player.Play(key, listed.Rows.Select(s => s.Key).ToArray(), source);
        }

        private void LikeRow(int index)
        {
            if (index >= 0 && index < Rows.Count) Like(Rows[index].Key);
        }

        private void Like(string key)
        {
            MenuClick.Ask();
            player.ToggleLike(key);
        }

        private void AddToQueue(string key)
        {
            MenuClick.Ask();
            player.Add(key);
        }

        private void QueueRow(int index)
        {
            if (index >= 0 && index < Rows.Count) AddToQueue(Rows[index].Key);
        }

        private void PlayQueued(long entry)
        {
            int at = player.Queue.IndexOfEntry(entry);
            MenuClick.AskIf(at >= 0 && player.Library?.Contains(player.Queue.UpNext[at]) == true);
            player.PlayQueued(at);
            FollowQueue();
        }

        private void ShuffleAll()
        {
            if (shown is not { } listed || listed.Rows.Count == 0) return;
            MenuClick.Ask();
            var source = new MusicSource(listed.For.Set, listed.For.Sort, listed.For.Query);
            player.ShuffleAll(listed.Rows.Select(s => s.Key).ToArray(), source);
            queueScroll = 0f;
            SelectQueued(0);
        }

        private void PlayMap()
        {
            if (player.CurrentSong is { } song) ShowMap(song);
        }

        private void ShowMap(MusicSong song)
        {
            MenuClick.Ask();
            environment.PlayMap(song);
        }

        private void LikeCurrent()
        {
            if (player.CurrentSong is { } song) Like(song.Key);
        }

        private void ClearQueue()
        {
            if (!MenuClick.AskIf(player.Clear())) return;
            environment.Cleared(() => player.UndoClear());
        }

        // ---------------------------------------------------------------- pointer

        private static MusicHit? HitAt(IReadOnlyList<MusicHit> hits, Vector2 canvasPoint)
        {
            // Later hits lie over earlier ones.
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                if (hits[i].Rect.Contains(canvasPoint)) return hits[i];
            }
            return null;
        }

        // The entry an icons-only rail names: the one under the pointer, or else the one the keyboard is on.
        private int NamedRailEntry()
        {
            int under = hover is { } at ? MenuRail.IndexAt(at, environment.RailStyle(), MusicView.Height) : -1;
            return under < 0 && focus == MusicFocus.Rail && Visibility.Visible ? railEntry : under;
        }

        // Where a click moves the keyboard focus: Enter then presses what was clicked, and Space plays or pauses instead of
        // being typed into the search box.
        private static MusicFocus? FocusAt(MusicHitKind kind) => kind switch
        {
            MusicHitKind.Rail => MusicFocus.Rail,
            MusicHitKind.Set => MusicFocus.Sets,
            MusicHitKind.Search => MusicFocus.Search,
            MusicHitKind.Sort => MusicFocus.Sort,
            MusicHitKind.ShuffleAll => MusicFocus.ShuffleAll,
            MusicHitKind.Row or MusicHitKind.RowLike or MusicHitKind.RowQueue => MusicFocus.List,
            MusicHitKind.PlayMap => MusicFocus.PlayMap,
            MusicHitKind.Like => MusicFocus.Like,
            MusicHitKind.Seek => MusicFocus.Seek,
            MusicHitKind.Shuffle => MusicFocus.Shuffle,
            MusicHitKind.Previous => MusicFocus.Previous,
            MusicHitKind.PlayPause => MusicFocus.PlayPause,
            MusicHitKind.Next => MusicFocus.Next,
            MusicHitKind.Repeat => MusicFocus.Repeat,
            MusicHitKind.Speed => MusicFocus.Speed,
            MusicHitKind.Mute => MusicFocus.Mute,
            MusicHitKind.Volume => MusicFocus.Volume,
            MusicHitKind.Clear => MusicFocus.Clear,
            MusicHitKind.QueueRow or MusicHitKind.QueueRemove => MusicFocus.Queue,
            MusicHitKind.Import => MusicFocus.Import,
            _ => null
        };

        public void PointerDown(Vector2 canvasPoint)
        {
            if (!IsOpen) return;
            CancelPointer();
            hover = canvasPoint;
            pressedAt = canvasPoint;
            var frame = drawn;
            if (frame.Shot is not { } shot || HitAt(frame.Hits, canvasPoint) is not { } hit) return;
            if (FocusAt(hit.Kind) is { } taken)
            {
                focus = taken;
                AskFor(taken);
            }
            switch (hit.Kind)
            {
                case MusicHitKind.Rail:
                    railEntry = hit.Index;
                    environment.OpenRail(hit.Index);
                    break;
                case MusicHitKind.UserPill:
                    MenuClick.Ask();
                    environment.OpenProfile();
                    break;
                case MusicHitKind.Set:
                    MenuClick.AskIf((MusicSet)hit.Index != set);
                    SelectSet((MusicSet)hit.Index);
                    break;
                case MusicHitKind.Sort:
                    CycleSort();
                    break;
                case MusicHitKind.ShuffleAll:
                    OnceListed(ShuffleAll);
                    break;
                case MusicHitKind.Row:
                case MusicHitKind.RowLike:
                case MusicHitKind.RowQueue:
                    ClickRow(shot, hit);
                    break;
                case MusicHitKind.PlayMap:
                    if (shot.Model.Now is { } playing && player.Library?.Find(playing.Key) is { } song) ShowMap(song);
                    break;
                case MusicHitKind.Like:
                    if (shot.Model.Now is { } heard) Like(heard.Key);
                    break;
                case MusicHitKind.Seek:
                    seekKey = shot.Model.Now?.Key;
                    if (seekKey == player.CurrentKey) dragSeek = SeekFraction(hit.Rect, canvasPoint.X);
                    break;
                case MusicHitKind.Shuffle:
                    player.ToggleShuffle();
                    break;
                case MusicHitKind.Previous:
                    player.Previous();
                    break;
                case MusicHitKind.PlayPause:
                    player.TogglePlay();
                    break;
                case MusicHitKind.Next:
                    MenuClick.AskIf(player.Next());
                    break;
                case MusicHitKind.Repeat:
                    player.CycleRepeat();
                    break;
                case MusicHitKind.Speed:
                    player.StepSpeed(1, wrap: true);
                    break;
                case MusicHitKind.Mute:
                    ToggleMute();
                    break;
                case MusicHitKind.Volume:
                    dragVolume = true;
                    DragVolume(canvasPoint.X);
                    break;
                case MusicHitKind.Clear:
                    ClearQueue();
                    break;
                case MusicHitKind.QueueRow:
                case MusicHitKind.QueueRemove:
                    PressQueued(shot, hit);
                    break;
                case MusicHitKind.Import:
                    environment.Import();
                    break;
            }
        }

        private void ClickRow(Snapshot shot, MusicHit hit)
        {
            if (shot.Listed is not { } listed || hit.Index >= listed.Rows.Count) return;
            string key = listed.Rows[hit.Index].Key;
            int at = IndexOf(Rows, key);
            row = at >= 0 ? at : hit.Index;
            switch (hit.Kind)
            {
                case MusicHitKind.RowLike:
                    column = 1;
                    Like(key);
                    break;
                case MusicHitKind.RowQueue:
                    column = 2;
                    if (player.Library?.Contains(key) == true) AddToQueue(key);
                    break;
                default:
                    column = 0;
                    Play(listed, key);
                    break;
            }
        }

        // A press on a queued song plays it when let go in place and drags it when moved; its cross removes it at once.
        private void PressQueued(Snapshot shot, MusicHit hit)
        {
            if (hit.Index >= shot.QueueEntries.Length) return;
            long entry = shot.QueueEntries[hit.Index];
            int at = player.Queue.IndexOfEntry(entry);
            if (at < 0) return;
            SelectQueued(at);
            if (hit.Kind == MusicHitKind.QueueRemove)
            {
                queueColumn = 1;
                RemoveQueued(entry);
                return;
            }
            queueColumn = 0;
            dragEntry = entry;
        }

        private static double SeekFraction(RectangleF bar, float x) => Math.Clamp((x - bar.X) / bar.Width, 0f, 1f);

        private void DragVolume(float x)
        {
            var slider = MusicView.VolumeRect;
            SetVolume((x - slider.X - 8f) / (slider.Width - 16f));
        }

        public void PointerMoved(Vector2 canvasPoint)
        {
            if (!IsOpen) return;
            hover = canvasPoint;
            if (dragSeek != null)
            {
                foreach (var hit in drawn.Hits)
                {
                    if (hit.Kind == MusicHitKind.Seek) dragSeek = SeekFraction(hit.Rect, canvasPoint.X);
                }
            }
            if (dragVolume) DragVolume(canvasPoint.X);
            if (dragEntry != 0) dragging |= Vector2.Distance(canvasPoint, pressedAt) > DragThreshold;
        }

        public void PointerUp(Vector2 canvasPoint)
        {
            if (!IsOpen) return;
            PointerMoved(canvasPoint);
            if (dragSeek is double fraction && player.CurrentKey == seekKey) player.Seek(fraction);
            int from = player.Queue.IndexOfEntry(dragEntry);
            if (from >= 0)
            {
                if (dragging)
                {
                    int to = DragTarget();
                    player.Move(from, to);
                    SelectQueued(to);
                }
                else
                {
                    PlayQueued(dragEntry);
                }
            }
            CancelPointer();
        }

        /// <summary>Forgets the pointer's position, as when it has left the window.</summary>
        public void ClearHover() => hover = null;

        /// <summary>Forgets a held press, as when the window loses focus.</summary>
        public void CancelPointer()
        {
            dragSeek = null;
            dragVolume = false;
            dragEntry = 0;
            dragging = false;
        }

        public void Wheel(float notches, Vector2 canvasPoint)
        {
            if (!IsOpen || !float.IsFinite(notches) || notches == 0f) return;
            hover = canvasPoint;
            if (MusicView.QueueArea.Contains(canvasPoint))
                queueScroll = Math.Clamp(queueScroll - notches * MusicView.QueuePitch, 0f, MusicView.MaxQueueScroll(player.Queue.UpNext.Count));
            else
                listScroll = Math.Clamp(listScroll - notches * MusicView.RowPitch * 2f, 0f, MusicView.MaxListScroll(Rows.Count));
        }
    }
}
