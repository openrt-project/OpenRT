using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.UI.Screens
{
    /// <summary>Whether the music screen has songs to show yet.</summary>
    public enum MusicLibraryState
    {
        Loading,
        Empty,
        Ready
    }

    /// <summary>A clickable part of the music screen.</summary>
    public enum MusicHitKind
    {
        /// <summary>A menu rail entry; the index is its position in the rail.</summary>
        Rail,
        UserPill,

        /// <summary>A set tab; the index is its <see cref="MusicSet"/>.</summary>
        Set,
        Search,
        Sort,
        ShuffleAll,
        ListArea,

        /// <summary>A song row, and its two buttons; the index is the row.</summary>
        Row,
        RowLike,
        RowQueue,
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
        QueueArea,

        /// <summary>A queued song and its remove button; the index is its place in Up next.</summary>
        QueueRow,
        QueueRemove,
        Import
    }

    public readonly record struct MusicHit(MusicHitKind Kind, int Index, RectangleF Rect);

    /// <summary>The song the right panel shows.</summary>
    /// <param name="Song">Null when the song is no longer in the library.</param>
    /// <param name="Warning">What is wrong with the song's music, or null.</param>
    /// <param name="Density">Bar heights from 0 to 1 for the seek bar, or null while they are read.</param>
    public sealed record MusicNowView(
        string Key, MusicSong? Song, bool Playing, bool Loading, string? Warning, double LengthMs, float[]? Density);

    /// <summary>Everything the music screen shows, apart from the playing position.</summary>
    public sealed record MusicViewModel
    {
        public MusicLibraryState Library { get; init; } = MusicLibraryState.Ready;

        /// <summary>The line beside the title: how many songs and how long they last.</summary>
        public string Summary { get; init; } = "";

        public MusicSet Set { get; init; }
        public string SortLabel { get; init; } = Texts.Common.SongTitle();
        public string Query { get; init; } = "";
        public IReadOnlyList<MusicSong> Rows { get; init; } = Array.Empty<MusicSong>();

        /// <summary>Whether the rows of the set, sort and search chosen are still being made.</summary>
        public bool Listing { get; init; }

        /// <summary>Whether songs of the library are not listed because they have no music of their own.</summary>
        public bool SongsLeftOut { get; init; }

        /// <summary>How far the song list is scrolled, in pixels.</summary>
        public float ListScroll { get; init; }

        public MusicNowView? Now { get; init; }
        public IReadOnlySet<string> Liked { get; init; } = new HashSet<string>();

        /// <summary>The songs whose music could not be played.</summary>
        public IReadOnlySet<string> Broken { get; init; } = new HashSet<string>();

        public IReadOnlyList<string> UpNext { get; init; } = Array.Empty<string>();
        public Func<string, MusicSong?> Find { get; init; } = _ => null;
        public float QueueScroll { get; init; }

        /// <summary>The place in Up next of the song being dragged and where it would land, or -1.</summary>
        public int DragFrom { get; init; } = -1;

        public int DragTo { get; init; } = -1;
        public bool Shuffle { get; init; }
        public RepeatMode Repeat { get; init; } = RepeatMode.All;

        /// <summary>Whether playback stops after the current song, with nothing queued and repeat off.</summary>
        public bool ListEnds { get; init; }
        public double Speed { get; init; } = 1.0;

        /// <summary>The music volume from 0 to 1.</summary>
        public float Volume { get; init; } = 1f;

        public bool Muted { get; init; }
        public SongSelectUserPill? UserPill { get; init; }
        public MenuRailStyle RailStyle { get; init; } = MenuRailStyle.IconsAndLabels;

        /// <summary>The rail entry whose name shows beside it, or -1.</summary>
        public int RailTooltip { get; init; } = -1;
    }

    /// <summary>
    /// Draws the music screen on a 1920 by 1080 canvas: the menu rail, the header, the song list at the left, and at the
    /// right the playing song with its controls and Up next. Only the rows in view are drawn. An instance keeps the numbers
    /// it formats, so keep one per screen.
    /// </summary>
    public sealed class MusicView
    {
        public const float Width = 1920f, Height = 1080f;
        public const int DensityBars = 92;

        public const float RowHeight = 66f;
        public const float RowPitch = 68f;
        public const float QueuePitch = 56f;

        public static readonly RectangleF LibraryPanel = new(116f, 92f, 1086f, 958f);
        public static readonly RectangleF NowPanel = new(1234f, 92f, 654f, 958f);
        public static readonly RectangleF ListArea = new(140f, 254f, 1038f, 782f);
        public static readonly RectangleF QueueArea = new(1262f, 612f, 598f, 424f);

        private const float HeaderHeight = 64f;
        private const float NowLeft = 1262f;
        private const float NowWidth = 598f;

        // Columns of the song list, from the left edge of a row.
        private const float CoverLeft = 14f, CoverSize = 50f;
        private const float TitleLeft = 78f, TitleWidth = 460f;
        private const float ModesLeft = 552f, ModesWidth = 170f;
        private const float BpmRight = 786f, LengthRight = 878f;
        private const float LikeLeft = 896f, QueueLeft = 954f, ActionSize = 46f;

        /// <summary>The tabs above the song list, from the left.</summary>
        public static readonly IReadOnlyList<MusicSet> Sets = new[]
        {
            MusicSet.AllSongs, MusicSet.Liked, MusicSet.RecentlyPlayed, MusicSet.MostPlayed
        };

        private static string SetLabel(MusicSet set) => set switch
        {
            MusicSet.Liked => Texts.Music.ShowHeartedSongs(),
            MusicSet.RecentlyPlayed => Texts.Music.ShowListeningHistory(),
            MusicSet.MostPlayed => Texts.Music.ShowFrequentSongs(),
            _ => Texts.Music.ShowWholeLibrary()
        };

        // A mode's name is chosen as it is drawn, so that nothing keeps it in the words of one language.
        internal static string ModeLabel(KeymodeKey mode) =>
            mode.Mode == GameMode.Typing ? Texts.Common.TypingMode()
            : mode.HasScratch ? Texts.Common.ModeKeysScratch(mode.KeyCount - mode.ScratchCount, mode.ScratchCount)
            : Texts.Common.ModeKeys(mode.KeyCount);

        private sealed record RowLabels(string Bpm, string Length);

        private readonly ConditionalWeakTable<MusicSong, RowLabels> labels = new();
        private long positionSecond = -1;
        private string positionLabel = "";
        private double lengthOfLabel = double.NaN;
        private string lengthLabel = "";

        private RowLabels LabelsOf(MusicSong song) => labels.GetValue(song, static s => new RowLabels(
            Math.Round(s.Bpm).ToString(CultureInfo.InvariantCulture),
            MusicTiming.FormatTime(s.Length.TotalMilliseconds)));

        /// <summary>The rows in view for a list scrolled by <paramref name="scroll"/>: the first one and how many.</summary>
        public static (int First, int Count) VisibleRows(float scroll, int total)
        {
            int first = Math.Clamp((int)(scroll / RowPitch), 0, Math.Max(0, total - 1));
            int count = (int)MathF.Ceiling(ListArea.Height / RowPitch) + 1;
            return (first, Math.Max(0, Math.Min(count, total - first)));
        }

        public static float MaxListScroll(int rows) => Math.Max(0f, rows * RowPitch - ListArea.Height);

        public static float MaxQueueScroll(int queued) => Math.Max(0f, queued * QueuePitch - QueueArea.Height);

        /// <summary>Draws the screen and returns what can be clicked, the most specific part last.</summary>
        /// <param name="art">Unpacks the covers of the rows in view; null draws only art already on disk.</param>
        public List<MusicHit> Draw(UiPainter p, MusicViewModel m, double positionMs, string? backdrop, SongArtLoader? art)
        {
            var hits = new List<MusicHit>(64);
            var c = p.Skin.Colours;
            p.FillScreen(c.Background);
            p.Backdrop(backdrop);

            DrawHeader(p, m, hits);
            p.Panel(LibraryPanel);
            p.Panel(NowPanel);
            switch (m.Library)
            {
                case MusicLibraryState.Loading:
                    // Shown where they will be, but not clickable until there are songs.
                    DrawTools(p, m, new List<MusicHit>());
                    DrawLoading(p);
                    break;
                case MusicLibraryState.Empty:
                    DrawNoSongs(p, m, hits);
                    break;
                default:
                    DrawLibrary(p, m, hits, art);
                    DrawNow(p, m, positionMs, hits, art);
                    break;
            }

            MenuRail.Draw(p, Height, m.RailStyle, RailDestination.Music);
            for (int i = 0; i < MenuRail.Entries.Count; i++)
                hits.Add(new MusicHit(MusicHitKind.Rail, i, MenuRail.EntryRect(i, m.RailStyle, Height)));
            if (m.RailStyle == MenuRailStyle.IconsOnly && m.RailTooltip >= 0) MenuRail.DrawTooltip(p, m.RailTooltip, Height);
            return hits;
        }

        private static void DrawHeader(UiPainter p, MusicViewModel m, List<MusicHit> hits)
        {
            var c = p.Skin.Colours;
            var bar = p.ToScreenEdges(new RectangleF(MenuRail.Width, 0f, Width - MenuRail.Width, HeaderHeight));
            p.Shadow(new RectangleF(bar.X, bar.Bottom - 2f, bar.Width, 4f), 0f, 10f, 0.14f, 3f);
            p.Fill(bar, c.Surface);
            p.Fill(new RectangleF(bar.X, bar.Bottom - 1f, bar.Width, 1f), c.Edge);

            float cy = HeaderHeight / 2f;
            float x = bar.X + 24f;
            x += p.TextMiddle(Texts.Common.MusicScreen(), x, cy, 24f, c.Text, FontFace.Display, FontWeight.Bold) + 24f;
            string summary = m.Library switch
            {
                MusicLibraryState.Loading => Texts.Music.SongsBusy(),
                MusicLibraryState.Empty => Texts.Music.LibraryEmpty(),
                _ => m.Summary
            };
            p.TextMiddle(summary, x, cy, 16f, c.Muted);

            if (m.UserPill is { } user)
                hits.Add(new MusicHit(MusicHitKind.UserPill, -1, PreviewScreens.DrawUserPill(p, Width - 24f, cy, user)));
        }

        // The sets, the search box with its buttons and the column names above the song list.
        private static void DrawTools(UiPainter p, MusicViewModel m, List<MusicHit> hits)
        {
            var c = p.Skin.Colours;
            float left = ListArea.X, right = ListArea.Right;

            float x = left;
            // By index, as the other loops of a frame are: walking the list as an interface would allocate.
            for (int i = 0; i < Sets.Count; i++)
            {
                var set = Sets[i];
                string label = SetLabel(set);
                float width = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 32f;
                var tab = new RectangleF(x, 112f, width, 38f);
                bool on = m.Set == set;
                p.Panel(tab, raised: true, highlighted: on);
                p.TextMiddle(label, tab.X + tab.Width / 2f, tab.Y + tab.Height / 2f, 15f, p.PanelText(on), FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits.Add(new MusicHit(MusicHitKind.Set, (int)set, tab));
                x += width + 10f;
            }

            float shuffleWidth = p.Measure(Texts.Music.PlayRandomOrder(), 15f, FontFace.Text, FontWeight.SemiBold) + 62f;
            const float sortWidth = 168f;
            var shuffle = new RectangleF(right - shuffleWidth, 166f, shuffleWidth, 42f);
            var sort = new RectangleF(shuffle.X - 12f - sortWidth, 166f, sortWidth, 42f);
            var search = new RectangleF(left, 166f, sort.X - 12f - left, 42f);
            KitControls.SearchBox(p, search, m.Query, Texts.Music.SearchBoxHint());
            hits.Add(new MusicHit(MusicHitKind.Search, -1, search));

            p.Panel(sort, raised: true);
            p.SortIcon(sort.X + 24f, sort.Y + 21f, 18f, c.Text);
            p.TextMiddle(m.SortLabel, sort.X + 44f, sort.Y + 21f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
            hits.Add(new MusicHit(MusicHitKind.Sort, -1, sort));

            p.Panel(shuffle, raised: true);
            p.ShuffleIcon(shuffle.X + 24f, shuffle.Y + 21f, 18f, c.Text);
            p.TextMiddle(Texts.Music.PlayRandomOrder(), shuffle.X + 44f, shuffle.Y + 21f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
            hits.Add(new MusicHit(MusicHitKind.ShuffleAll, -1, shuffle));

            p.TextMiddle(Texts.Common.SongHeading(), left + TitleLeft, 232f, 14f, c.Muted);
            p.TextMiddle(Texts.Music.ModesHeading(), left + ModesLeft, 232f, 14f, c.Muted);
            p.TextMiddle(Texts.Common.SongTempo(), left + BpmRight, 232f, 14f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
            p.TextMiddle(Texts.Common.SongLength(), left + LengthRight, 232f, 14f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
            p.Divider(left, 247f, ListArea.Width);
        }

        private void DrawLibrary(UiPainter p, MusicViewModel m, List<MusicHit> hits, SongArtLoader? art)
        {
            float left = ListArea.X;
            DrawTools(p, m, hits);
            hits.Add(new MusicHit(MusicHitKind.ListArea, -1, ListArea));
            if (m.Rows.Count == 0)
            {
                // An empty list is only called empty once it has been made.
                if (!m.Listing) DrawNothingListed(p, m);
                return;
            }

            var (first, count) = VisibleRows(m.ListScroll, m.Rows.Count);
            p.Renderer.PushScissor(ListArea);
            for (int i = first; i < first + count; i++)
            {
                var row = new RectangleF(left, ListArea.Y + i * RowPitch - m.ListScroll, ListArea.Width, RowHeight);
                DrawRow(p, m, m.Rows[i], i, row, i - first - count / 2, hits, art);
            }
            p.Renderer.PopScissor();
            Scrollbar(p, new RectangleF(ListArea.Right + 8f, ListArea.Y, 4f, ListArea.Height), m.ListScroll, m.Rows.Count * RowPitch);
        }

        private static void DrawNothingListed(UiPainter p, MusicViewModel m)
        {
            var c = p.Skin.Colours;
            float cx = ListArea.X + ListArea.Width / 2f, cy = ListArea.Y + ListArea.Height / 2f - 40f;
            bool searching = m.Query.Length > 0;
            string line = searching
                ? p.Fit(Texts.Music.SearchListEmpty(m.Query), ListArea.Width - 80f, 17f)
                : m.Set switch
                {
                    MusicSet.Liked => Texts.Music.HeartedListEmpty(),
                    MusicSet.AllSongs => Texts.Music.LibraryNoAudio(),
                    _ => Texts.Music.HistoryListEmpty()
                };
            p.TextMiddle(searching ? Texts.Common.SearchNoResults() : Texts.Music.ListEmpty(), cx, cy, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
            p.TextMiddle(line, cx, cy + 40f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
        }

        private void DrawRow(UiPainter p, MusicViewModel m, MusicSong song, int index, RectangleF row, int fromCentre,
            List<MusicHit> hits, SongArtLoader? art)
        {
            var c = p.Skin.Colours;
            float radius = Math.Min(10f, p.Skin.Shape.Radius);
            bool current = m.Now?.Key == song.Key;
            var under = p.PanelFace().Fill;
            if (current)
            {
                under = p.PanelFace(raised: true).Fill;
                p.Fill(row, under, radius);
                p.Outline(row, radius, 1.5f, c.Accent);
            }

            // Clicks outside the list's area belong to whatever is drawn there, not to the part of a row scissored away.
            var shown = Clip(row, ListArea);
            if (shown.Height > 0f) hits.Add(new MusicHit(MusicHitKind.Row, index, shown));

            Cover(p, new RectangleF(row.X + CoverLeft, row.Y + 8f, CoverSize, CoverSize), song, Math.Min(8f, p.Skin.Shape.Radius), Math.Abs(fromCentre), art);

            var title = current ? c.AccentOn(under, UiContrastCheck.NormalText) : c.Text;
            p.Text(p.Fit(song.Title, TitleWidth, 17f, FontFace.Text, FontWeight.SemiBold), row.X + TitleLeft, row.Y + 11f, 17f, title, FontFace.Text, FontWeight.SemiBold);
            bool broken = m.Broken.Contains(song.Key);
            string second = broken ? Texts.Music.RowAudioBroken() : p.Fit(song.Artist, TitleWidth, 15f);
            p.Text(second, row.X + TitleLeft, row.Y + 36f, 15f, broken ? DangerText(c, under) : c.Muted);

            var values = LabelsOf(song);
            DrawModes(p, song.Modes, row.X + ModesLeft, row.Y + 21f, under);
            float cy = row.Y + row.Height / 2f;
            p.TextMiddle(values.Bpm, row.X + BpmRight, cy, 15f, c.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Right, tabular: true);
            p.TextMiddle(values.Length, row.X + LengthRight, cy, 15f, c.Text, FontFace.Mono, FontWeight.Medium, TextAlign.Right, tabular: true);

            var like = new RectangleF(row.X + LikeLeft, cy - ActionSize / 2f, ActionSize, ActionSize);
            var queue = new RectangleF(row.X + QueueLeft, cy - ActionSize / 2f, ActionSize, ActionSize);
            bool liked = m.Liked.Contains(song.Key);
            p.HeartIcon(like.X + ActionSize / 2f, cy, 21f, liked, liked ? c.AccentOn(under) : c.Muted);
            p.QueueAddIcon(queue.X + ActionSize / 2f, cy, 22f, c.Muted);
            if (Clip(like, ListArea) is { Height: > 0f } likeShown) hits.Add(new MusicHit(MusicHitKind.RowLike, index, likeShown));
            if (Clip(queue, ListArea) is { Height: > 0f } queueShown) hits.Add(new MusicHit(MusicHitKind.RowQueue, index, queueShown));
        }

        private static void DrawModes(UiPainter p, IReadOnlyList<KeymodeKey> modes, float x, float y, Colour4 under)
        {
            var c = p.Skin.Colours;
            var chip = UiPainter.Over(c.Text.MultiplyAlpha(0.08f), under);
            float right = x + ModesWidth;
            for (int i = 0; i < modes.Count; i++)
            {
                string name = ModeLabel(modes[i]);
                float width = p.Measure(name, 14f, FontFace.Text, FontWeight.SemiBold) + 16f;
                // What does not fit is counted, so that no mode goes missing without a sign.
                float room = i == modes.Count - 1 ? 0f : 30f;
                if (x + width + room > right)
                {
                    p.TextMiddle($"+{modes.Count - i}", x, y + 12f, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                    return;
                }
                p.Fill(new RectangleF(x, y, width, 24f), chip, 12f);
                p.TextMiddle(name, x + width / 2f, y + 12f, 14f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                x += width + 4f;
            }
        }

        // The danger colour as small text: on a light theme the skin's own step is too pale to read on a panel.
        private static Colour4 DangerText(UiColours c, Colour4 surface) => UiColourMath.ReadableOn(c.Danger, UiContrastCheck.NormalText, surface);

        private static RectangleF Clip(RectangleF r, RectangleF area)
        {
            float top = Math.Max(r.Y, area.Y), bottom = Math.Min(r.Bottom, area.Bottom);
            return new RectangleF(r.X, top, r.Width, Math.Max(0f, bottom - top));
        }

        private static void Cover(UiPainter p, RectangleF r, MusicSong song, float radius, int distance, SongArtLoader? art)
        {
            var set = song.Set;
            string? path = set.BackgroundFilePath;
            bool pending = false;
            if (path == null && set.ArchivePath != null && art != null)
            {
                art.Request(set, distance);
                pending = !art.IsUnpacked(set);
            }
            p.SongArt(r, path, pending, ArtPlaceholder.SeedOf(song.Title, song.Artist), radius);
        }

        private static void Scrollbar(UiPainter p, RectangleF track, float scroll, float content)
        {
            if (content <= track.Height) return;
            float thumb = Math.Max(32f, track.Height * track.Height / content);
            float y = track.Y + (track.Height - thumb) * Math.Clamp(scroll / (content - track.Height), 0f, 1f);
            p.Fill(new RectangleF(track.X, y, track.Width, thumb), p.Skin.Colours.Muted, 2f);
        }

        // ---------------------------------------------------------------- now playing

        private void DrawNow(UiPainter p, MusicViewModel m, double positionMs, List<MusicHit> hits, SongArtLoader? art)
        {
            var c = p.Skin.Colours;
            var face = p.PanelFace().Fill;
            if (m.Now is not { } now)
            {
                // The controls and the queue stay below, so the message sits where the song would.
                Blank(p, NowPanel, 200f, Texts.Music.PlayerIdle(), Texts.Music.PlayerIdleHint());
            }
            else
            {
                DrawSong(p, m, now, hits, art);
                DrawSeek(p, now, positionMs, hits);
            }
            DrawDeck(p, m, hits, face);
            DrawQueue(p, m, hits, art);
        }

        private void DrawSong(UiPainter p, MusicViewModel m, MusicNowView now, List<MusicHit> hits, SongArtLoader? art)
        {
            var c = p.Skin.Colours;
            var face = p.PanelFace().Fill;
            var cover = new RectangleF(NowLeft, 116f, 196f, 196f);
            float radius = Math.Min(12f, p.Skin.Shape.Radius);
            const float textLeft = NowLeft + 218f, textWidth = NowWidth - 218f;

            if (now.Song is not { } song)
            {
                p.SongArt(cover, null, false, ArtPlaceholder.SeedOf("", ""), radius);
                p.Text(Texts.Music.SongGone(), textLeft, 120f, 28f, c.Text, FontFace.Display, FontWeight.Bold);
                return;
            }

            Cover(p, cover, song, radius, -1, art);
            p.Text(p.Fit(song.Title, textWidth, 28f, FontFace.Display, FontWeight.Bold), textLeft, 116f, 28f, c.Text, FontFace.Display, FontWeight.Bold);
            p.Text(p.Fit(song.Artist, textWidth, 18f), textLeft, 156f, 18f, c.Muted);

            var chip = UiPainter.Over(c.Text.MultiplyAlpha(0.08f), face);
            float x = textLeft, y = 188f;
            var values = LabelsOf(song);
            for (int i = 0; i < song.Modes.Count; i++) Chip(ModeLabel(song.Modes[i]));
            Chip(Texts.Music.CurrentTempo(values.Bpm));
            if (song.Mapper.Length > 0) Chip(p.Fit(Texts.Common.ChartAuthor(song.Mapper), textWidth - 24f, 14f, FontFace.Text, FontWeight.SemiBold));

            void Chip(string text)
            {
                float width = p.Measure(text, 14f, FontFace.Text, FontWeight.SemiBold) + 20f;
                if (x + width > textLeft + textWidth && x > textLeft)
                {
                    x = textLeft;
                    y += 30f;
                }
                // Two lines of chips; more would run into the buttons.
                if (y > 222f) return;
                p.Fill(new RectangleF(x, y, width, 26f), chip, 13f);
                p.TextMiddle(text, x + width / 2f, y + 13f, 14f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                x += width + 7f;
            }

            float playWidth = p.Measure(Texts.Music.ShowInSongSelect(), 16f, FontFace.Text, FontWeight.SemiBold) + 40f;
            var play = new RectangleF(textLeft, 264f, playWidth, 42f);
            p.Button(play, Texts.Music.ShowInSongSelect(), primary: true);
            hits.Add(new MusicHit(MusicHitKind.PlayMap, -1, play));

            var like = new RectangleF(play.Right + 10f, 264f, 42f, 42f);
            bool liked = m.Liked.Contains(now.Key);
            p.HeartIcon(like.X + 21f, like.Y + 21f, 24f, liked, liked ? c.AccentOn(face) : c.Muted);
            hits.Add(new MusicHit(MusicHitKind.Like, -1, like));
        }

        private void DrawSeek(UiPainter p, MusicNowView now, double positionMs, List<MusicHit> hits)
        {
            var c = p.Skin.Colours;
            if (now.Warning is { } warning)
            {
                var box = new RectangleF(NowLeft, 334f, NowWidth, 62f);
                p.Outline(box, Math.Min(10f, p.Skin.Shape.Radius), 1.5f, c.Danger);
                p.TextMiddle(p.Fit(warning, NowWidth - 30f, 15f), box.X + 15f, box.Y + box.Height / 2f, 15f, DangerText(c, p.PanelFace().Fill));
                return;
            }

            var wave = new RectangleF(NowLeft, 334f, NowWidth, 62f);
            var track = UiPainter.Over(c.Text.MultiplyAlpha(0.14f), p.PanelFace().Fill);
            double fraction = now.LengthMs > 0.0 ? Math.Clamp(positionMs / now.LengthMs, 0.0, 1.0) : 0.0;
            float step = wave.Width / DensityBars;
            for (int i = 0; i < DensityBars; i++)
            {
                float level = now.Density is { } density && i < density.Length ? density[i] : 0f;
                // A span without notes still shows a short bar, which is where a click seeks to.
                float height = 6f + level * (wave.Height - 6f);
                p.Fill(new RectangleF(wave.X + i * step, wave.Bottom - height, step - 2f, height),
                    (i + 0.5) / DensityBars <= fraction ? c.Accent : track, 2f);
            }
            hits.Add(new MusicHit(MusicHitKind.Seek, -1, wave));

            long second = (long)(Math.Max(0.0, positionMs) / 1000.0);
            if (second != positionSecond)
            {
                positionSecond = second;
                positionLabel = MusicTiming.FormatTime(second * 1000.0);
            }
            if (now.LengthMs != lengthOfLabel)
            {
                lengthOfLabel = now.LengthMs;
                lengthLabel = MusicTiming.FormatTime(now.LengthMs);
            }
            p.Text(positionLabel, wave.X, 403f, 15f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Left, tabular: true);
            if (now.Loading) p.Text(Texts.Common.AudioOpening(), wave.X + wave.Width / 2f, 403f, 15f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            p.Text(lengthLabel, wave.Right, 403f, 15f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Right, tabular: true);
        }

        private static void DrawDeck(UiPainter p, MusicViewModel m, List<MusicHit> hits, Colour4 face)
        {
            var c = p.Skin.Colours;
            var accent = c.AccentOn(face);
            const float cy = 460f, size = 46f, play = 60f, gap = 12f;
            float x = NowLeft + (NowWidth - (size * 4f + play + gap * 4f)) / 2f;

            RectangleF Slot(MusicHitKind kind, float width)
            {
                var r = new RectangleF(x, cy - width / 2f, width, width);
                hits.Add(new MusicHit(kind, -1, r));
                x += width + gap;
                return r;
            }

            var shuffle = Slot(MusicHitKind.Shuffle, size);
            if (m.Shuffle) p.Fill(shuffle, UiPainter.Over(c.Accent.MultiplyAlpha(0.18f), face), size / 2f);
            p.ShuffleIcon(shuffle.X + size / 2f, cy, 23f, m.Shuffle ? c.Text : c.Muted);
            if (m.Shuffle) p.Circle(shuffle.X + size / 2f, shuffle.Bottom - 3f, 3f, accent);

            var previous = Slot(MusicHitKind.Previous, size);
            p.PreviousIcon(previous.X + size / 2f, cy, 26f, c.Text);

            var toggle = Slot(MusicHitKind.PlayPause, play);
            p.Circle(toggle.X + play / 2f, cy, play / 2f, c.Accent);
            if (m.Now is { Playing: true }) p.PauseIcon(toggle.X + play / 2f, cy, 28f, c.OnAccent);
            else p.PlayIcon(toggle.X + play / 2f, cy, 28f, c.OnAccent);

            var next = Slot(MusicHitKind.Next, size);
            p.NextIcon(next.X + size / 2f, cy, 26f, c.Text);

            var repeat = Slot(MusicHitKind.Repeat, size);
            bool repeating = m.Repeat != RepeatMode.Off;
            if (repeating) p.Fill(repeat, UiPainter.Over(c.Accent.MultiplyAlpha(0.18f), face), size / 2f);
            p.RepeatIcon(repeat.X + size / 2f, cy, 23f, m.Repeat == RepeatMode.One, repeating ? c.Text : c.Muted);
            if (repeating) p.Circle(repeat.X + size / 2f, repeat.Bottom - 3f, 3f, accent);

            var speed = new RectangleF(NowLeft, 506f, 104f, 38f);
            p.Panel(speed, raised: true);
            p.SpeedIcon(speed.X + 22f, speed.Y + 19f, 18f, c.Text);
            p.TextMiddle(SpeedLabel(m.Speed), speed.X + 40f, speed.Y + 19f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
            hits.Add(new MusicHit(MusicHitKind.Speed, -1, speed));

            var mute = new RectangleF(speed.Right + 16f, 506f, 38f, 38f);
            float level = m.Muted ? 0f : m.Volume;
            if (m.Muted) p.SpeakerMutedIcon(mute.X + 19f, mute.Y + 19f, 24f, c.Text, face);
            else p.SpeakerIcon(mute.X + 19f, mute.Y + 19f, 24f, (int)MathF.Ceiling(level * UiPainter.SpeakerWaveCount), c.Text);
            hits.Add(new MusicHit(MusicHitKind.Mute, -1, mute));

            var volume = VolumeRect;
            var track = UiPainter.Over(c.Text.MultiplyAlpha(0.14f), face);
            var bar = new RectangleF(volume.X + 8f, volume.Y + volume.Height / 2f - 2f, volume.Width - 16f, 4f);
            p.Bar(bar, level, c.Accent, track);
            p.Circle(bar.X + bar.Width * level, bar.Y + 2f, 7f, c.Accent);
            hits.Add(new MusicHit(MusicHitKind.Volume, -1, volume));
        }

        /// <summary>The volume slider, with 8 pixels of room at each end of its track.</summary>
        public static readonly RectangleF VolumeRect = new(1430f, 511f, 438f, 28f);

        // The number of each speed, written once: the label around it is a text, which keeps what it built for each number.
        private static readonly Dictionary<double, string> SpeedNumbers = BuildSpeedNumbers();

        private static Dictionary<double, string> BuildSpeedNumbers()
        {
            var result = new Dictionary<double, string>();
            foreach (double speed in MusicPlayer.Speeds) result[speed] = speed.ToString("0.0#", CultureInfo.InvariantCulture);
            return result;
        }

        private static string SpeedLabel(double speed) =>
            Texts.Common.SpeedFactor(SpeedNumbers.TryGetValue(speed, out var number) ? number : "1.0");

        // ---------------------------------------------------------------- up next

        private void DrawQueue(UiPainter p, MusicViewModel m, List<MusicHit> hits, SongArtLoader? art)
        {
            var c = p.Skin.Colours;
            var face = p.PanelFace().Fill;
            p.Divider(NowLeft, 562f, NowWidth);
            float width = p.TextMiddle(Texts.Music.QueueHeading(), NowLeft, 589f, 17f, c.Text, FontFace.Text, FontWeight.Bold);
            int count = m.UpNext.Count;
            if (count > 0)
            {
                p.TextMiddle(Texts.Common.SongCount(count), NowLeft + width + 10f, 589f, 15f, c.Muted);
                float clearWidth = p.Measure(Texts.Music.RemoveQueuedSongs(), 15f, FontFace.Text, FontWeight.SemiBold) + 20f;
                var clear = new RectangleF(NowLeft + NowWidth - clearWidth, 573f, clearWidth, 32f);
                p.TextMiddle(Texts.Music.RemoveQueuedSongs(), clear.X + clearWidth / 2f, 589f, 15f, c.AccentOn(face, UiContrastCheck.NormalText), FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits.Add(new MusicHit(MusicHitKind.Clear, -1, clear));
            }

            hits.Add(new MusicHit(MusicHitKind.QueueArea, -1, QueueArea));
            if (count == 0)
            {
                if (WhatFollows(m) is { } line)
                    p.TextMiddle(line, NowLeft + NowWidth / 2f, QueueArea.Y + 90f, 15f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                return;
            }

            int first = Math.Clamp((int)(m.QueueScroll / QueuePitch), 0, count - 1);
            int last = Math.Min(count, first + (int)MathF.Ceiling(QueueArea.Height / QueuePitch) + 1);
            p.Renderer.PushScissor(QueueArea);
            for (int i = first; i < last; i++)
            {
                var row = new RectangleF(NowLeft, QueueArea.Y + i * QueuePitch - m.QueueScroll, NowWidth - 8f, QueuePitch);
                float cy = row.Y + row.Height / 2f;
                if (i == m.DragFrom) p.Fill(row, UiPainter.Over(c.Text.MultiplyAlpha(0.08f), face), 8f);
                if (m.DragFrom >= 0 && i == m.DragTo && m.DragTo != m.DragFrom)
                    p.Fill(new RectangleF(row.X, m.DragTo < m.DragFrom ? row.Y : row.Bottom - 2f, row.Width, 2f), c.Accent);

                if (Clip(row, QueueArea) is { Height: > 0f } shown) hits.Add(new MusicHit(MusicHitKind.QueueRow, i, shown));
                p.GrabIcon(row.X + 9f, cy, 18f, c.Muted);
                var song = m.Find(m.UpNext[i]);
                var cover = new RectangleF(row.X + 30f, cy - 21f, 42f, 42f);
                const float textLeft = 84f, textWidth = 390f;
                if (song == null)
                {
                    p.SongArt(cover, null, false, ArtPlaceholder.SeedOf("", ""), 8f);
                    p.TextMiddle(Texts.Music.SongGone(), row.X + textLeft, cy, 15f, c.Muted);
                }
                else
                {
                    Cover(p, cover, song, Math.Min(8f, p.Skin.Shape.Radius), i - first, art);
                    p.Text(p.Fit(song.Title, textWidth, 16f, FontFace.Text, FontWeight.SemiBold), row.X + textLeft, row.Y + 8f, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                    bool broken = m.Broken.Contains(song.Key);
                    p.Text(broken ? Texts.Music.RowAudioBroken() : p.Fit(song.Artist, textWidth, 14f), row.X + textLeft, row.Y + 30f, 14f, broken ? DangerText(c, face) : c.Muted);
                    p.TextMiddle(LabelsOf(song).Length, row.Right - 48f, cy, 14f, c.Muted, FontFace.Mono, FontWeight.Medium, TextAlign.Right, tabular: true);
                }

                var remove = new RectangleF(row.Right - 36f, cy - 18f, 36f, 36f);
                p.RemoveIcon(remove.X + 18f, cy, 18f, c.Muted);
                if (Clip(remove, QueueArea) is { Height: > 0f } removeShown) hits.Add(new MusicHit(MusicHitKind.QueueRemove, i, removeShown));
            }
            p.Renderer.PopScissor();
            Scrollbar(p, new RectangleF(QueueArea.Right - 2f, QueueArea.Y, 4f, QueueArea.Height), m.QueueScroll, count * QueuePitch);
        }

        // What plays after this song while nothing is queued; null with no song, or one that cannot be played.
        private static string? WhatFollows(MusicViewModel m) =>
            m.Now is not { Warning: null } ? null
            : m.Repeat == RepeatMode.One ? Texts.Music.QueueEmptyRepeatOne()
            : m.ListEnds ? Texts.Music.QueueEmptyListEnds()
            : m.Shuffle ? Texts.Music.QueueEmptyShuffle()
            : Texts.Music.QueueEmptyListOrder();

        // ---------------------------------------------------------------- states

        // A heading at centerY with a line under it, both centered on the panel.
        private static void Blank(UiPainter p, RectangleF panel, float cy, string heading, string line)
        {
            var c = p.Skin.Colours;
            float cx = panel.X + panel.Width / 2f;
            p.TextMiddle(heading, cx, cy, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
            p.TextMiddle(line, cx, cy + 40f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
        }

        private static void DrawNoSongs(UiPainter p, MusicViewModel m, List<MusicHit> hits)
        {
            string line = m.SongsLeftOut ? Texts.Music.LibraryNoAudio() : Texts.Music.LibraryEmptyHint();
            Blank(p, LibraryPanel, LibraryPanel.Y + LibraryPanel.Height / 2f - 40f, Texts.Music.LibraryEmpty(), line);
            var c = p.Skin.Colours;
            float cx = LibraryPanel.X + LibraryPanel.Width / 2f, cy = LibraryPanel.Y + LibraryPanel.Height / 2f;
            float width = p.Measure(Texts.Music.AddSongs(), 16f, FontFace.Text, FontWeight.SemiBold) + 44f;
            var import = new RectangleF(cx - width / 2f, cy + 36f, width, 44f);
            p.Button(import, Texts.Music.AddSongs(), primary: true);
            hits.Add(new MusicHit(MusicHitKind.Import, -1, import));

            float nx = NowPanel.X + NowPanel.Width / 2f;
            p.TextMiddle(Texts.Music.PlayerIdle(), nx, cy - 40f, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
            p.TextMiddle(Texts.Music.PlayerEmptyHint(), nx, cy, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
        }

        private static void DrawLoading(UiPainter p)
        {
            for (int i = 0; i < 11; i++)
            {
                float y = ListArea.Y + i * RowPitch;
                p.Skeleton(new RectangleF(ListArea.X + CoverLeft, y + 8f, CoverSize, CoverSize), 8f);
                p.Skeleton(new RectangleF(ListArea.X + TitleLeft, y + 14f, TitleWidth * (0.4f + i * 13 % 35 / 100f), 17f));
                p.Skeleton(new RectangleF(ListArea.X + TitleLeft, y + 40f, TitleWidth * 0.24f, 13f));
                p.Skeleton(new RectangleF(ListArea.X + ModesLeft, y + 21f, 60f, 25f));
                p.Skeleton(new RectangleF(ListArea.X + BpmRight - 40f, y + 26f, 40f, 15f));
                p.Skeleton(new RectangleF(ListArea.X + LengthRight - 44f, y + 26f, 44f, 15f));
            }
            p.Skeleton(new RectangleF(NowLeft, 116f, 196f, 196f), 12f);
            p.Skeleton(new RectangleF(NowLeft + 218f, 120f, 285f, 30f));
            p.Skeleton(new RectangleF(NowLeft + 218f, 164f, 170f, 18f));
            p.Skeleton(new RectangleF(NowLeft, 334f, NowWidth, 62f), 8f);
        }
    }
}
