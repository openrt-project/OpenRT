using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Audio;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Preview;

namespace OpenRT.UI.Kit
{
    /// <summary>What the music player shows: a song playing or paused, the next song loading, or no song to play.</summary>
    public enum MusicPlayerState
    {
        Playing,
        Paused,
        Loading,
        NothingToPlay
    }

    /// <summary>
    /// What the music player shows. It holds no screen state, so any screen can hand it the song it plays.
    /// </summary>
    /// <param name="PositionMs">How far into the song the music is, in milliseconds.</param>
    /// <param name="LengthMs">The song's length in milliseconds; 0 or less when unknown, which leaves the seek bar out.</param>
    /// <param name="CanPrevious">Whether the previous button acts; drawn dimmed and not clickable when false.</param>
    /// <param name="CanNext">Whether the next button acts; drawn dimmed and not clickable when false.</param>
    public sealed record NowPlaying(string Title, string Artist, double PositionMs, double LengthMs, MusicPlayerState State, bool CanPrevious, bool CanNext)
    {
        /// <summary>The song's cover, drawn before the buttons; null draws the player without one.</summary>
        public PlayerCover? Cover { get; init; }

        /// <summary>Whether the song is liked, which draws the heart after the title; null draws none.</summary>
        public bool? Liked { get; init; }

        /// <summary>Whether a click on the cover or the title opens the music screen.</summary>
        public bool CanOpen { get; init; }
    }

    /// <summary>The cover art the music player shows.</summary>
    /// <param name="Path">The picture, or null when the song has none (or none yet).</param>
    /// <param name="Pending">Whether a picture may still arrive.</param>
    /// <param name="Seed">What the stand-in picture is made from (<see cref="ArtPlaceholder.SeedOf"/>).</param>
    public sealed record PlayerCover(string? Path, bool Pending, uint Seed);

    /// <summary>What a click on a part of the music player asks for.</summary>
    public enum MusicPlayerAction
    {
        Previous,
        PlayPause,
        Next,

        /// <summary>The seek bar; <see cref="MusicPlayerBar.SeekFraction"/> turns the pointer's x into where it points.</summary>
        Seek,

        /// <summary>The heart.</summary>
        Like,

        /// <summary>The cover and the title.</summary>
        Open
    }

    /// <summary>A clickable part of the music player, in the units of the rectangle it was drawn in.</summary>
    public readonly record struct MusicPlayerHit(MusicPlayerAction Action, RectangleF Rect);

    /// <summary>The pointer as the music player draws it: where it is (for hover) and, while the seek bar is dragged, where it points.</summary>
    /// <param name="Position">The pointer's position, or null when it is not over the screen.</param>
    /// <param name="SeekFraction">0 to 1 along the seek bar while it is being dragged, otherwise null.</param>
    public readonly record struct MusicPlayerPointer(Vector2? Position, double? SeekFraction);

    /// <summary>
    /// A compact now-playing player: previous, play or pause and next buttons, the song's title and artist, and a seek bar with
    /// the elapsed and total time. It draws into the rectangle it is given and returns what can be clicked there; the screen
    /// decides what a click does. An instance caches the text it fits and the time labels it formats, so keep one per place the
    /// player is drawn.
    /// </summary>
    public sealed class MusicPlayerBar
    {
        /// <summary>The widest the player grows.</summary>
        public const float MaxWidth = 620f;

        /// <summary>The player's height, panel depth included.</summary>
        public const float Height = 56f;

        /// <summary>A gap narrower than this, between the controls on either side, leaves no room for the player.</summary>
        public const float MinGapWidth = 260f;

        /// <summary>The space kept clear between the player and the controls on either side of it.</summary>
        public const float EdgeGap = 32f;

        private const float CoverSize = 40f;
        private const float CoverPadding = 6f;
        private const float CoverGap = 10f;

        private const float Padding = 12f;
        private const float SmallButtonRadius = 15f;
        private const float PlayButtonRadius = 19f;
        private const float ButtonGap = 4f;
        private const float TextGap = 14f;
        private const float TextRight = 16f;
        private const float HeartRadius = 15f;
        // The heart's share of the panel, between the end of the text and the panel's edge.
        private const float HeartRoom = 34f;
        private const float TitleRowHeight = 27f;
        private const float TitleSize = 16f;
        private const float ArtistSize = 15f;
        private const float TimeSize = 14f;
        // The width of one digit of the time labels at TimeSize; each label gets a slot this wide per character of the total
        // time, so the layout needs no text measuring.
        private const float TimeCharWidth = 8.6f;
        private const float LoadingLabelWidth = 58f;
        private const float BarGap = 10f;
        private const float BarHeight = 4f;
        private const float KnobRadius = 6f;
        private const float SeekPad = 8f;
        private const float SeekHitHalfHeight = 10f;
        private const float MinBarWidth = 24f;
        private const float ArtistGap = 12f;
        // Where the lines of text wait for their texture when many arrive at once (see TextPriority.Budgeted).
        private const int TextRank = 2000;

        private readonly record struct Layout(
            Vector2 Previous, Vector2 Play, Vector2 Next, float TextLeft, float TextRight, float TitleY, float RowY,
            RectangleF Bar, float SlotWidth, bool HasBar);

        /// <summary>
        /// Where the player sits in a bar <paramref name="bar"/> tall: centered between <paramref name="freeLeft"/> and
        /// <paramref name="freeRight"/>, the inner edges of the controls on either side, at most <see cref="MaxWidth"/> wide.
        /// An empty rectangle when the gap is narrower than <see cref="MinGapWidth"/> once the clear space is kept.
        /// </summary>
        public static RectangleF PlaceIn(RectangleF bar, float freeLeft, float freeRight)
        {
            float available = freeRight - freeLeft - EdgeGap * 2f;
            if (available < MinGapWidth) return new RectangleF(0f, 0f, 0f, 0f);
            float width = Math.Min(MaxWidth, available);
            return new RectangleF(freeLeft + EdgeGap + (available - width) / 2f, bar.Y + (bar.Height - Height) / 2f, width, Height);
        }

        /// <summary>
        /// The clickable parts of a player whose panel is <paramref name="box"/> (the rectangle it was drawn in, less the panel's
        /// depth) showing <paramref name="model"/>. A disabled button, and the seek bar of a song without a known length or still
        /// loading, have none.
        /// </summary>
        public static IReadOnlyList<MusicPlayerHit> HitRegions(RectangleF box, NowPlaying model)
        {
            var hits = new List<MusicPlayerHit>(7);
            if (box.Width <= 0f || box.Height <= 0f) return hits;
            var layout = LayoutOf(box, model);
            bool song = model.State != MusicPlayerState.NothingToPlay;
            if (song && model.CanOpen)
            {
                if (model.Cover != null) hits.Add(new MusicPlayerHit(MusicPlayerAction.Open, CoverRect(box)));
                hits.Add(new MusicPlayerHit(MusicPlayerAction.Open, new RectangleF(layout.TextLeft, box.Y, layout.TextRight - layout.TextLeft, TitleRowHeight)));
            }
            if (song && model.Liked != null) hits.Add(new MusicPlayerHit(MusicPlayerAction.Like, Around(HeartCentre(box), HeartRadius)));
            if (model.CanPrevious) hits.Add(new MusicPlayerHit(MusicPlayerAction.Previous, Around(layout.Previous, SmallButtonRadius)));
            if (model.State is MusicPlayerState.Playing or MusicPlayerState.Paused)
                hits.Add(new MusicPlayerHit(MusicPlayerAction.PlayPause, Around(layout.Play, PlayButtonRadius)));
            if (model.CanNext) hits.Add(new MusicPlayerHit(MusicPlayerAction.Next, Around(layout.Next, SmallButtonRadius)));
            if (layout.HasBar && model.State is MusicPlayerState.Playing or MusicPlayerState.Paused)
                hits.Add(new MusicPlayerHit(MusicPlayerAction.Seek, SeekRect(layout)));
            return hits;
        }

        /// <summary>What lies at <paramref name="point"/> (see <see cref="HitRegions"/>), or null.</summary>
        public static MusicPlayerAction? HitTest(RectangleF box, NowPlaying model, Vector2 point)
        {
            foreach (var hit in HitRegions(box, model))
            {
                if (hit.Rect.Contains(point)) return hit.Action;
            }
            return null;
        }

        /// <summary>Where along the seek bar the pointer at <paramref name="x"/> points, from 0 to 1, for the <see cref="MusicPlayerAction.Seek"/> region <paramref name="seekRect"/>.</summary>
        public static double SeekFraction(RectangleF seekRect, float x)
        {
            float track = seekRect.Width - SeekPad * 2f;
            return track <= 0f ? 0.0 : Math.Clamp((x - seekRect.X - SeekPad) / track, 0f, 1f);
        }

        private static RectangleF Around(Vector2 centre, float radius) => new(centre.X - radius, centre.Y - radius, radius * 2f, radius * 2f);

        private static RectangleF SeekRect(Layout layout) =>
            new(layout.Bar.X - SeekPad, layout.RowY - SeekHitHalfHeight, layout.Bar.Width + SeekPad * 2f, SeekHitHalfHeight * 2f);

        private static Layout LayoutOf(RectangleF box, NowPlaying model)
        {
            float cy = box.Y + box.Height / 2f;
            float buttonsLeft = model.Cover == null ? box.X + Padding : box.X + CoverPadding + CoverSize + CoverGap;
            float previousX = buttonsLeft + SmallButtonRadius;
            float playX = previousX + SmallButtonRadius + ButtonGap + PlayButtonRadius;
            float nextX = playX + PlayButtonRadius + ButtonGap + SmallButtonRadius;
            float textLeft = nextX + SmallButtonRadius + TextGap;
            bool heart = model.Liked != null && model.State != MusicPlayerState.NothingToPlay;
            float textRight = box.Right - TextRight - (heart ? HeartRoom : 0f);
            float rowY = box.Bottom - 15f;

            float slot = MusicTiming.TimeLabelLength(model.LengthMs) * TimeCharWidth;
            RectangleF bar;
            if (model.State == MusicPlayerState.Loading)
                bar = new RectangleF(textLeft + LoadingLabelWidth + BarGap, rowY - BarHeight / 2f, textRight - textLeft - LoadingLabelWidth - BarGap, BarHeight);
            else
                bar = new RectangleF(textLeft + slot + BarGap, rowY - BarHeight / 2f, textRight - textLeft - (slot + BarGap) * 2f, BarHeight);

            bool hasBar = model.State != MusicPlayerState.NothingToPlay && bar.Width >= MinBarWidth
                && (model.State == MusicPlayerState.Loading || model.LengthMs > 0.0);
            return new Layout(new Vector2(previousX, cy), new Vector2(playX, cy), new Vector2(nextX, cy), textLeft, textRight, box.Y + 17f, rowY, bar, slot, hasBar);
        }

        private static RectangleF CoverRect(RectangleF box) =>
            new(box.X + CoverPadding, box.Y + (box.Height - CoverSize) / 2f, CoverSize, CoverSize);

        private static Vector2 HeartCentre(RectangleF box) => new(box.Right - 8f - HeartRadius, box.Y + box.Height / 2f);

        // ---------------------------------------------------------------- drawing

        private bool fitted;
        private string fitTitle = "", fitArtist = "";
        private string fitTitleSource = "", fitArtistSource = "";
        private float fitWidth = -1f;
        private float artistOffset;
        private string nothingLine = "", nothingSource = "";
        private float nothingWidth = -1f;
        private long elapsedSecond = -1;
        private string elapsedLabel = "";
        private double totalMs = double.NaN;
        private string totalLabel = "";

        /// <summary>
        /// Draws the player in <paramref name="r"/> (as placed by <see cref="PlaceIn"/>) and returns its clickable parts in the
        /// same units. Nothing is drawn, and nothing returned, for an empty rectangle.
        /// </summary>
        public IReadOnlyList<MusicPlayerHit> Draw(UiPainter p, RectangleF r, NowPlaying model, MusicPlayerPointer pointer)
        {
            if (r.Width <= 0f || r.Height <= 0f) return Array.Empty<MusicPlayerHit>();

            var skin = p.Skin;
            var c = skin.Colours;
            var box = new RectangleF(r.X, r.Y, r.Width, r.Height - p.PanelDepth());
            p.Panel(box);
            var under = p.PanelFace().Fill;
            var hits = HitRegions(box, model);
            var layout = LayoutOf(box, model);
            MusicPlayerAction? hover = null;
            if (pointer.Position is Vector2 at)
            {
                foreach (var hit in hits)
                {
                    if (hit.Rect.Contains(at)) hover = hit.Action;
                }
            }

            if (model.Cover is { } cover)
            {
                p.SongArt(CoverRect(box), cover.Path, cover.Pending, cover.Seed, Math.Min(7f, skin.Shape.Radius));
            }
            DrawButtons(p, layout, model, hover, under);
            if (model.Liked is bool liked && model.State != MusicPlayerState.NothingToPlay)
            {
                var heart = HeartCentre(box);
                if (hover == MusicPlayerAction.Like) p.Circle(heart.X, heart.Y, HeartRadius, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), under));
                p.HeartIcon(heart.X, heart.Y, 19f, liked, liked ? c.AccentOn(under) : c.Muted);
            }

            bool nothing = model.State == MusicPlayerState.NothingToPlay;
            float width = layout.TextRight - layout.TextLeft;
            if (nothing)
            {
                p.TextMiddle(NothingLine(p, width), layout.TextLeft, box.Y + box.Height / 2f, TitleSize, c.Muted, FontFace.Text, FontWeight.SemiBold);
                return hits;
            }

            DrawTitle(p, layout, model, width);
            DrawSeekRow(p, layout, model, pointer, hover, under);
            return hits;
        }

        private void DrawButtons(UiPainter p, Layout layout, NowPlaying model, MusicPlayerAction? hover, Colour4 under)
        {
            var c = p.Skin.Colours;
            var wash = UiPainter.Over(c.Text.MultiplyAlpha(0.10f), under);

            if (hover == MusicPlayerAction.Previous) p.Circle(layout.Previous.X, layout.Previous.Y, SmallButtonRadius, wash);
            p.PreviousIcon(layout.Previous.X, layout.Previous.Y, 18f, model.CanPrevious ? c.Text : c.Faint);

            bool canPlay = model.State is MusicPlayerState.Playing or MusicPlayerState.Paused;
            if (canPlay)
            {
                var face = hover == MusicPlayerAction.PlayPause ? Colour4.Lerp(c.Accent, Colour4.White, 0.16f) : c.Accent;
                p.Circle(layout.Play.X, layout.Play.Y, PlayButtonRadius, face);
                if (model.State == MusicPlayerState.Playing) p.PauseIcon(layout.Play.X, layout.Play.Y, 18f, c.OnAccent);
                else p.PlayIcon(layout.Play.X, layout.Play.Y, 18f, c.OnAccent);
            }
            else
            {
                p.Circle(layout.Play.X, layout.Play.Y, PlayButtonRadius, UiPainter.Over(c.Text.MultiplyAlpha(0.08f), under));
                p.PlayIcon(layout.Play.X, layout.Play.Y, 18f, c.Faint);
            }

            if (hover == MusicPlayerAction.Next) p.Circle(layout.Next.X, layout.Next.Y, SmallButtonRadius, wash);
            p.NextIcon(layout.Next.X, layout.Next.Y, 18f, model.CanNext ? c.Text : c.Faint);
        }

        private void DrawTitle(UiPainter p, Layout layout, NowPlaying model, float width)
        {
            var c = p.Skin.Colours;
            // The title and artist change with the song, not with the frame: they are cut to fit once per song and width, and
            // a song change that arrives with many other new lines may show them a frame late.
            string title = PreviewChart.TitleWords(model.Title), artist = PreviewChart.ArtistWords(model.Artist);
            if (!fitted || fitWidth != width || fitTitleSource != title || fitArtistSource != artist)
            {
                fitted = true;
                fitArtistSource = artist;
                fitTitleSource = title;
                fitWidth = width;
                fitArtist = p.Fit(artist, width * 0.38f, ArtistSize, FontFace.Text, FontWeight.Regular);
                float artistWidth = artist.Length == 0 ? 0f : p.Measure(fitArtist, ArtistSize, FontFace.Text, FontWeight.Regular);
                fitTitle = p.Fit(title, width - artistWidth - (artistWidth > 0f ? ArtistGap : 0f), TitleSize, FontFace.Text, FontWeight.Bold);
                float titleWidth = p.Measure(fitTitle, TitleSize, FontFace.Text, FontWeight.Bold);
                artistOffset = titleWidth + ArtistGap;
            }

            using var scope = p.WithTextPriority(TextPriority.Budgeted, TextRank);
            p.TextMiddle(fitTitle, layout.TextLeft, layout.TitleY, TitleSize, c.Text, FontFace.Text, FontWeight.Bold);
            if (fitArtist.Length > 0) p.TextMiddle(fitArtist, layout.TextLeft + artistOffset, layout.TitleY, ArtistSize, c.Muted, FontFace.Text, FontWeight.Regular);
        }

        private void DrawSeekRow(UiPainter p, Layout layout, NowPlaying model, MusicPlayerPointer pointer, MusicPlayerAction? hover, Colour4 under)
        {
            var skin = p.Skin;
            var c = skin.Colours;
            var track = UiPainter.Over(c.Text.MultiplyAlpha(0.14f), under);

            if (model.State == MusicPlayerState.Loading)
            {
                p.TextMiddle(Texts.Common.AudioOpening(), layout.TextLeft, layout.RowY, TimeSize, c.Muted, FontFace.Text, FontWeight.Medium);
                if (layout.HasBar) p.Bar(layout.Bar, 0f, c.Accent, track);
                return;
            }

            bool dragging = pointer.SeekFraction.HasValue && model.LengthMs > 0.0;
            double position = dragging ? pointer.SeekFraction!.Value * model.LengthMs : model.PositionMs;
            p.TextMiddle(ElapsedLabel(position), layout.TextLeft, layout.RowY, TimeSize, c.Muted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Left, tabular: true);
            if (model.LengthMs > 0.0)
                p.TextMiddle(TotalLabel(model.LengthMs), layout.TextRight, layout.RowY, TimeSize, c.Muted, skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, tabular: true);
            if (!layout.HasBar) return;

            float fraction = model.LengthMs > 0.0 ? (float)Math.Clamp(position / model.LengthMs, 0.0, 1.0) : 0f;
            p.Bar(layout.Bar, fraction, c.Accent, track);
            bool raised = dragging || hover == MusicPlayerAction.Seek;
            p.Circle(layout.Bar.X + layout.Bar.Width * fraction, layout.RowY, raised ? KnobRadius + 1f : KnobRadius, c.Accent);
        }

        private string ElapsedLabel(double positionMs)
        {
            long second = positionMs < 0.0 || double.IsNaN(positionMs) ? 0 : (long)(positionMs / 1000.0);
            if (second != elapsedSecond)
            {
                elapsedSecond = second;
                elapsedLabel = MusicTiming.FormatTime(second * 1000.0);
            }
            return elapsedLabel;
        }

        private string TotalLabel(double lengthMs)
        {
            if (lengthMs != totalMs)
            {
                totalMs = lengthMs;
                totalLabel = MusicTiming.FormatTime(lengthMs);
            }
            return totalLabel;
        }

        private string NothingLine(UiPainter p, float width)
        {
            string words = Texts.Sidebar.PlayerEmpty();
            if (nothingWidth != width || !ReferenceEquals(nothingSource, words))
            {
                nothingWidth = width;
                nothingSource = words;
                nothingLine = p.Fit(words, width, TitleSize, FontFace.Text, FontWeight.SemiBold);
            }
            return nothingLine;
        }
    }
}
