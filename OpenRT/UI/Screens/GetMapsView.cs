using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.MapDownloads;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.UI.Screens
{
    /// <summary>A clickable part of the page that searches and downloads maps.</summary>
    public enum GetMapsHitKind
    {
        /// <summary>A menu rail entry; the index is its position in the rail.</summary>
        Rail,
        UserPill,

        /// <summary>A part of the header player; the index is its <see cref="MusicPlayerAction"/>.</summary>
        Player,
        Search,

        /// <summary>The grid or the list button; the index is 0 for the grid.</summary>
        Layout,
        ModeButton,

        /// <summary>An order button; the index is its <see cref="MapSort"/>.</summary>
        Sort,

        /// <summary>The handles of the difficulty slider, and its track.</summary>
        Lowest,
        Highest,
        Range,
        Unowned,
        FiltersButton,
        ModeChoice,

        /// <summary>A row of the filters list; the index is its <see cref="GetMapsFilter"/>.</summary>
        FilterRow,
        PanelArea,
        Clear,

        /// <summary>A button by its <see cref="GetMapsButton"/>.</summary>
        Button,
        ResultsArea,

        /// <summary>A map and what lies on it; the index is its place in the list.</summary>
        Card,
        Pick,
        CardPreview,
        CardAction,
        CardCancel,
        DetailPreview,
        DetailAction,
        DetailCancel,
        QueueArea,

        /// <summary>The buttons of a download; the index is its place in the queue.</summary>
        QueuePause,
        QueueCancel,
        QueuePlay,
        QueueRetry,

        /// <summary>The line of the day's limit of downloads, which explains itself and has nothing to press.</summary>
        DownloadLimit,

        /// <summary>A control of the sign-in card; the index is its <see cref="GetMapsSignInPart"/>.</summary>
        SignIn,

        /// <summary>A row of the account's panel; the index is its <see cref="GetMapsAccountRow"/>.</summary>
        AccountRow
    }

    public readonly record struct GetMapsHit(GetMapsHitKind Kind, int Index, RectangleF Rect);

    /// <summary>
    /// Draws the page that searches and downloads maps on a 1920 by 1080 canvas: the menu rail, the header, the maps with
    /// their search and filters at the left, and at the right the facts about one map and the downloads. Only the maps in
    /// view are drawn. An instance keeps what it has formatted, so keep one per screen.
    /// </summary>
    public sealed partial class GetMapsView
    {
        public const float Width = 1920f, Height = 1080f;

        /// <summary>The top of the difficulty slider, which stands for itself and everything above.</summary>
        public const int HighestRating = 60;

        public const int GridColumns = 4;
        public const float CardHeight = 298f;
        public const float GridPitch = 316f;
        public const float RowHeight = 66f;
        public const float ListPitch = 68f;
        public const float QueuePitch = 56f;

        /// <summary>The space above the first map inside the list's own area.</summary>
        public const float ListPad = 6f;

        public static readonly RectangleF ShopPanel = new(116f, 88f, 1256f, 934f);
        public static readonly RectangleF SearchBox = new(136f, 106f, 1120f, 44f);

        private const float HeaderHeight = 64f;
        private const float Bottom = 1022f;
        private const float ContentLeft = 136f, ContentWidth = 1216f;
        private const float SideLeft = 1396f, SideWidth = 492f;
        private const float FilterTop = 162f, FilterHeight = 40f;
        private const float ResultsTop = 212f;
        private const float BannerHeight = 46f, BannerRoom = 54f;
        private const float CloseRoom = 56f, ColumnRoom = 30f;
        private const float BulkHeight = 72f;
        private const float CardGap = 14f;
        private const float CoverHeight = 138f;
        // The lines at the foot of the downloads: the free space, and the day's limit.
        private const float FootRow = 28f;
        private const float QueueFoot = 14f + 2 * FootRow;
        private const float InfoSize = 15f;
        // The box that explains the day's limit.
        private const float TipPad = 13f, TipLine = 21f, TipHeading = 15f, TipText = 14f;

        // Placeholder maps drawn while the first maps are on their way, and at the end of the list while the next are.
        private const int LoadingCards = 12, MoreCards = 6, MoreRows = 4;
        // Free space below this is warned about, whatever is chosen.
        private const long LittleFreeBytes = 100L * 1024 * 1024;

        /// <summary>Where the maps scroll, which shrinks for what stands above and below them.</summary>
        public static RectangleF ResultsArea(GetMapsViewModel m) =>
            ResultsArea(m.Grid, m.Banner != GetMapsBanner.None, m.Page == GetMapsPage.CloseMatches, m.Chosen.Count > 0);

        public static RectangleF ResultsArea(bool grid, bool banner, bool closeMatches, bool choosing)
        {
            float top = ResultsTop + (banner ? BannerRoom : 0f) + (closeMatches ? CloseRoom : 0f) + (grid ? 0f : ColumnRoom);
            float bottom = choosing ? Bottom - BulkHeight : Bottom - 8f;
            return new RectangleF(ContentLeft, top, ContentWidth, bottom - top);
        }

        public static int Columns(bool grid) => grid ? GridColumns : 1;

        public static float Pitch(bool grid) => grid ? GridPitch : ListPitch;

        public static int RowsOf(int maps, bool grid) => grid ? (maps + GridColumns - 1) / GridColumns : maps;

        /// <summary>The first map in view and how many there are, for a list scrolled by <paramref name="scroll"/>.</summary>
        public static (int First, int Count) Visible(float scroll, int maps, bool grid, float areaHeight)
        {
            float pitch = Pitch(grid);
            int columns = Columns(grid);
            int firstRow = Math.Max(0, (int)((scroll - ListPad) / pitch));
            int rows = (int)MathF.Ceiling(areaHeight / pitch) + 1;
            int first = Math.Min(firstRow * columns, Math.Max(0, maps - 1));
            return (first, Math.Max(0, Math.Min(rows * columns, maps - first)));
        }

        public static RectangleF CardRect(int index, RectangleF area, float scroll, bool grid)
        {
            if (!grid) return new RectangleF(area.X, area.Y + ListPad + index * ListPitch - scroll, area.Width, RowHeight);
            float width = (area.Width - CardGap * (GridColumns - 1)) / GridColumns;
            return new RectangleF(area.X + index % GridColumns * (width + CardGap), area.Y + ListPad + index / GridColumns * GridPitch - scroll,
                width, CardHeight);
        }

        /// <summary>
        /// The box of the downloads at the bottom right, which grows with them. The line of the day's limit has its room also
        /// while that is not known, so that nothing moves when it is.
        /// </summary>
        public static RectangleF QueuePanel(int downloads)
        {
            float height = downloads == 0 ? 24f + 2 * FootRow : Math.Min(248f, 50f + downloads * QueuePitch) + QueueFoot;
            return new RectangleF(SideLeft, Bottom - height, SideWidth, height);
        }

        /// <summary>The line of the day's limit, which keeps its place whatever stands above it.</summary>
        public static readonly RectangleF LimitRow = new(SideLeft + 10f, Bottom - 10f - FootRow, SideWidth - 20f, FootRow);

        public static RectangleF QueueList(int downloads)
        {
            var panel = QueuePanel(downloads);
            return new RectangleF(panel.X + 14f, panel.Y + 48f, panel.Width - 28f, Math.Max(0f, panel.Height - 48f - QueueFoot));
        }

        public static float MaxQueueScroll(int downloads) => Math.Max(0f, downloads * QueuePitch - QueueList(downloads).Height);

        /// <summary>The rows of the filters list, from the top.</summary>
        public static IReadOnlyList<GetMapsFilter> FilterRows(bool manyModes, bool manyGames) =>
            manyModes
                ? manyGames ? AllFilters : FiltersWithoutGame
                : manyGames ? FiltersWithoutUnowned : PlainFilters;

        private static readonly GetMapsFilter[] AllFilters =
            { GetMapsFilter.Unowned, GetMapsFilter.Length, GetMapsFilter.Language, GetMapsFilter.Game, GetMapsFilter.Explicit };

        private static readonly GetMapsFilter[] FiltersWithoutGame =
            { GetMapsFilter.Unowned, GetMapsFilter.Length, GetMapsFilter.Language, GetMapsFilter.Explicit };

        private static readonly GetMapsFilter[] FiltersWithoutUnowned =
            { GetMapsFilter.Length, GetMapsFilter.Language, GetMapsFilter.Game, GetMapsFilter.Explicit };

        private static readonly GetMapsFilter[] PlainFilters = { GetMapsFilter.Length, GetMapsFilter.Language, GetMapsFilter.Explicit };

        // What one draw collects. The list is null for a frame that looks like the one before, whose parts still hold.
        private List<GetMapsHit>? hits;
        private (GetMapsHitKind Kind, int Index)? focused;
        private RectangleF focusedRect;

        private readonly MusicPlayerBar playerBar = new();
        private readonly Dictionary<int, TextBuilt<string>> hidden = new();
        private readonly TextWrapCache wrapped = new();

        private void Add(GetMapsHitKind kind, int index, RectangleF rect)
        {
            hits?.Add(new GetMapsHit(kind, index, rect));
            if (focused is (var wanted, int at) && wanted == kind && at == index) focusedRect = rect;
        }

        private string Hidden(int count)
        {
            if (!hidden.TryGetValue(count, out var text))
                hidden[count] = text = new TextBuilt<string>(() => Texts.GetMaps.HiddenCount(count));
            return text.Value;
        }

        /// <summary>Draws the page.</summary>
        /// <param name="clickable">Receives what can be clicked, the most specific part last; null when it is not wanted.</param>
        /// <param name="preview">How far the sounding preview has played, from 0 to 1.</param>
        /// <param name="player">The header player's model; null draws none.</param>
        /// <param name="showFocus">Whether the keyboard is in use, so that the focused control is ringed.</param>
        public void Draw(UiPainter p, GetMapsViewModel m, List<GetMapsHit>? clickable, double preview = 0.0, NowPlaying? player = null,
            string? backdrop = null, bool showFocus = false)
        {
            hits = clickable;
            focused = showFocus ? FocusedPart(m) : null;
            focusedRect = default;
            var c = p.Skin.Colours;
            p.FillScreen(c.Background);
            p.Backdrop(backdrop);
            DrawHeader(p, m, player);

            if (m.Page == GetMapsPage.SignIn && m.SignIn is { } card)
            {
                DrawSignIn(p, m, card);
            }
            else if (IsUnavailable(m.Page))
            {
                DrawUnavailable(p, m);
            }
            else
            {
                p.Panel(ShopPanel);
                DrawSearch(p, m);
                DrawFilterRow(p, m);
                DrawBanner(p, m);
                DrawResults(p, m, preview);
                DrawChosenBar(p, m);
                DrawDetails(p, m, preview);
                DrawDownloads(p, m);
                DrawHints(p, m);
                DrawOpenPanel(p, m);
                DrawLimitTip(p, m);
            }
            // Over every page, as the player card is on every page.
            if (m.Panel == GetMapsPanel.Account && m.Account is { } account) DrawAccount(p, m, account);

            MenuRail.Draw(p, Height, m.RailStyle, RailDestination.GetMaps);
            for (int i = 0; i < MenuRail.Entries.Count; i++) Add(GetMapsHitKind.Rail, i, MenuRail.EntryRect(i, m.RailStyle, Height));
            if (m.RailStyle == MenuRailStyle.IconsOnly && m.RailTooltip >= 0) MenuRail.DrawTooltip(p, m.RailTooltip, Height);

            if (focusedRect.Width > 0f)
            {
                var ring = new RectangleF(focusedRect.X - 3f, focusedRect.Y - 3f, focusedRect.Width + 6f, focusedRect.Height + 6f);
                p.Outline(ring, p.Skin.Shape.Radius + 3f, 3f, c.Accent);
            }
            hits = null;
        }

        // The part the keyboard focus is on; the index is -1 for a part there is one of.
        private (GetMapsHitKind Kind, int Index)? FocusedPart(GetMapsViewModel m)
        {
            // A field of the sign-in card says with its own edge that it has the focus, and while a sign-in is checked Enter
            // presses nothing on the card.
            if (m.Panel == GetMapsPanel.None && (m.Focus is GetMapsFocus.SignInName or GetMapsFocus.SignInPassword
                || (m.Focus == GetMapsFocus.SignInSubmit && m.SignIn?.Stage == SignInStage.Checking))) return null;
            if (m.Panel == GetMapsPanel.Modes) return (GetMapsHitKind.ModeChoice, m.PanelCursor);
            if (m.Panel == GetMapsPanel.Account)
            {
                if (m.Account is not { } account) return null;
                return (GetMapsHitKind.AccountRow, (int)account.Rows[Math.Clamp(m.PanelCursor, 0, account.Rows.Count - 1)]);
            }
            if (m.Panel == GetMapsPanel.Filters)
            {
                var rows = FilterRows(m.ManyModes, m.ManyGames);
                return (GetMapsHitKind.FilterRow, (int)rows[Math.Clamp(m.PanelCursor, 0, rows.Count - 1)]);
            }
            int at = m.Current != null ? m.CurrentIndex : -1;
            int job = m.FocusIndex / 2;
            return m.Focus switch
            {
                GetMapsFocus.Search => (GetMapsHitKind.Search, -1),
                GetMapsFocus.Layout => (GetMapsHitKind.Layout, m.Grid ? 0 : 1),
                GetMapsFocus.Mode => (GetMapsHitKind.ModeButton, -1),
                GetMapsFocus.Sort => (GetMapsHitKind.Sort, m.FocusIndex),
                GetMapsFocus.Lowest => (GetMapsHitKind.Lowest, -1),
                GetMapsFocus.Highest => (GetMapsHitKind.Highest, -1),
                GetMapsFocus.Unowned => (GetMapsHitKind.Unowned, -1),
                GetMapsFocus.Filters => (GetMapsHitKind.FiltersButton, -1),
                GetMapsFocus.Clear => (GetMapsHitKind.Clear, -1),
                GetMapsFocus.Banner => (GetMapsHitKind.Button, (int)LineButton(m.Banner, m.FocusIndex)),
                GetMapsFocus.State => (GetMapsHitKind.Button, (int)StateButton(m.Page, m.FocusIndex)),
                GetMapsFocus.ChooseAll => (GetMapsHitKind.Button, (int)GetMapsButton.ChooseAll),
                GetMapsFocus.ClearChosen => (GetMapsHitKind.Button, (int)GetMapsButton.ClearChosen),
                GetMapsFocus.DownloadChosen => (GetMapsHitKind.Button, (int)GetMapsButton.DownloadChosen),
                GetMapsFocus.List => at >= 0 ? (GetMapsHitKind.Card, at) : null,
                GetMapsFocus.Preview => (GetMapsHitKind.DetailPreview, -1),
                GetMapsFocus.Action => (GetMapsHitKind.DetailAction, -1),
                GetMapsFocus.QueueHeader => (GetMapsHitKind.Button,
                    (int)(m.FocusIndex == 0 ? GetMapsButton.PauseAll : GetMapsButton.ClearFinished)),
                GetMapsFocus.Queue when job < m.Queue.Count => m.FocusIndex % 2 == 1 && !m.Queue[job].Finished
                    ? (GetMapsHitKind.QueueCancel, job)
                    : (m.Queue[job].Finished ? GetMapsHitKind.QueuePlay : m.Queue[job].Failed ? GetMapsHitKind.QueueRetry : GetMapsHitKind.QueuePause, job),
                GetMapsFocus.DownloadLimit => (GetMapsHitKind.DownloadLimit, -1),
                GetMapsFocus.Player => (GetMapsHitKind.Player, m.FocusIndex),
                GetMapsFocus.Account => (GetMapsHitKind.UserPill, -1),
                >= GetMapsFocus.SignInName and <= GetMapsFocus.SignInSubmit =>
                    (GetMapsHitKind.SignIn, m.Focus.Value - GetMapsFocus.SignInName),
                _ => null
            };
        }

        /// <summary>The button of an empty or failed page at <paramref name="index"/>.</summary>
        public static GetMapsButton StateButton(GetMapsPage page, int index) => page switch
        {
            GetMapsPage.NothingFound => GetMapsButton.ClearEverything,
            GetMapsPage.AllOwned => GetMapsButton.ShowOwned,
            GetMapsPage.OwnedSoFar => GetMapsButton.LookFurther,
            _ when index != 0 => GetMapsButton.PlayOwn,
            GetMapsPage.GameTooOld => GetMapsButton.OpenReleases,
            _ => GetMapsButton.Retry
        };

        /// <summary>Whether the server gives nothing that could be shown, so that the page says why instead.</summary>
        public static bool IsUnavailable(GetMapsPage page) =>
            page is GetMapsPage.Offline or GetMapsPage.Closed or GetMapsPage.Unreachable or GetMapsPage.GameTooOld;

        // ---------------------------------------------------------------- header

        private void DrawHeader(UiPainter p, GetMapsViewModel m, NowPlaying? player)
        {
            var c = p.Skin.Colours;
            var bar = p.ToScreenEdges(new RectangleF(MenuRail.Width, 0f, Width - MenuRail.Width, HeaderHeight));
            p.Shadow(new RectangleF(bar.X, bar.Bottom - 2f, bar.Width, 4f), 0f, 10f, 0.14f, 3f);
            p.Fill(bar, c.Surface);
            p.Fill(new RectangleF(bar.X, bar.Bottom - 1f, bar.Width, 1f), c.Edge);

            float cy = HeaderHeight / 2f;
            p.TextMiddle(Texts.GetMaps.ScreenName(), bar.X + 24f, cy, 24f, c.Text, FontFace.Display, FontWeight.Bold);

            float right = Width - 24f;
            if (m.UserPill is { } user)
            {
                var pill = PreviewScreens.DrawUserPill(p, right, cy, user);
                Add(GetMapsHitKind.UserPill, -1, pill);
                right = pill.X - 16f;
            }
            if (player == null) return;
            var area = new RectangleF(right - 470f, (HeaderHeight - MusicPlayerBar.Height) / 2f, 470f, MusicPlayerBar.Height);
            var parts = playerBar.Draw(p, area, player, new MusicPlayerPointer(m.Hover, null));
            for (int i = 0; i < parts.Count; i++) Add(GetMapsHitKind.Player, (int)parts[i].Action, parts[i].Rect);
        }

        // ---------------------------------------------------------------- search and filters

        private void DrawSearch(UiPainter p, GetMapsViewModel m)
        {
            KitControls.SearchBox(p, SearchBox, m.Query, m.SearchHint?.Value ?? Texts.GetMaps.SearchBoxHint());
            Add(GetMapsHitKind.Search, -1, SearchBox);
            for (int i = 0; i < 2; i++)
            {
                var button = new RectangleF(SearchBox.Right + 10f + i * 46f, SearchBox.Y + 2f, 42f, 40f);
                bool on = (i == 0) == m.Grid;
                p.Panel(button, raised: true, highlighted: on);
                var colour = p.PanelText(on);
                float x = button.X + 12f, y = button.Y + 11f;
                if (i == 0)
                {
                    for (int tile = 0; tile < 4; tile++)
                        p.Fill(new RectangleF(x + tile % 2 * 10f, y + tile / 2 * 10f, 8f, 8f), colour, 2f);
                }
                else
                {
                    for (int line = 0; line < 3; line++) p.Fill(new RectangleF(x, y + 1f + line * 7f, 18f, 3f), colour, 1.5f);
                }
                Add(GetMapsHitKind.Layout, i, button);
            }
        }

        private void DrawFilterRow(UiPainter p, GetMapsViewModel m)
        {
            var c = p.Skin.Colours;
            float x = ContentLeft, cy = FilterTop + FilterHeight / 2f;

            if (m.ManyModes)
            {
                var mode = new RectangleF(x, FilterTop, 150f, FilterHeight);
                p.Panel(mode, raised: true, highlighted: m.Panel == GetMapsPanel.Modes);
                var text = p.PanelText(m.Panel == GetMapsPanel.Modes);
                Line(p, ModeButtonLabel(m), 108f, mode.X + 14f, cy, 15f, text, FontFace.Text, FontWeight.SemiBold, role: UiTextRole.DropdownValue);
                KitControls.Chevron(p, mode.Right - 18f, cy, false, text);
                Add(GetMapsHitKind.ModeButton, -1, mode);
                x = mode.Right + 12f;
            }

            for (int i = 0; i < 3; i++)
            {
                var sort = (MapSort)i;
                string label = sort == MapSort.Newest ? Texts.GetMaps.OrderNewest()
                    : sort == MapSort.Title ? Texts.Common.SongTitle() : Texts.Common.ChartDifficulty();
                bool on = m.Sort == sort;
                float width = p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + (sort == MapSort.Newest ? 28f : 42f);
                var button = new RectangleF(x, FilterTop + 3f, width, FilterHeight - 6f);
                p.Panel(button, raised: true, highlighted: on);
                p.TextMiddle(label, button.X + 14f, cy, 15f, p.PanelText(on), FontFace.Text, FontWeight.SemiBold);
                if (on && sort != MapSort.Newest) Arrow(p, button.Right - 16f, cy, m.Ascending, p.PanelText(on));
                Add(GetMapsHitKind.Sort, i, button);
                x = button.Right + 6f;
            }
            x += 6f;

            x = DrawRange(p, m, x) + 12f;

            if (!m.ManyModes)
            {
                float width = p.Measure(Texts.GetMaps.ShowUnownedOnly(), 15f, FontFace.Text, FontWeight.SemiBold) + 54f;
                var unowned = new RectangleF(x, FilterTop, width, FilterHeight);
                p.Panel(unowned, raised: true);
                CheckBox(p, unowned.X + 14f, cy, m.UnownedOnly);
                p.TextMiddle(Texts.GetMaps.ShowUnownedOnly(), unowned.X + 42f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                Add(GetMapsHitKind.Unowned, -1, unowned);
                x = unowned.Right + 12f;
            }

            float more = p.Measure(Texts.GetMaps.OpenFilters(), 15f, FontFace.Text, FontWeight.SemiBold) + 30f + (m.TuckedCount != null ? 30f : 0f);
            var filters = new RectangleF(x, FilterTop, more, FilterHeight);
            bool open = m.Panel == GetMapsPanel.Filters;
            p.Panel(filters, raised: true, highlighted: open);
            float after = p.TextMiddle(Texts.GetMaps.OpenFilters(), filters.X + 15f, cy, 15f, p.PanelText(open), FontFace.Text, FontWeight.SemiBold);
            if (m.TuckedCount is { } tucked)
            {
                float left = filters.X + 15f + after + 8f;
                p.Fill(new RectangleF(left, cy - 11f, 22f, 22f), c.Accent, 11f);
                p.TextMiddle(tucked.Value, left + 11f, cy, 14f, c.OnAccent, FontFace.Text, FontWeight.Bold, TextAlign.Centre);
            }
            Add(GetMapsHitKind.FiltersButton, -1, filters);

            if (!m.FiltersOn) return;
            float clearWidth = p.Measure(Texts.GetMaps.ClearFilters(), 15f, FontFace.Text, FontWeight.SemiBold) + 16f;
            var clear = new RectangleF(ContentLeft + ContentWidth - clearWidth, FilterTop + 4f, clearWidth, FilterHeight - 8f);
            p.TextMiddle(Texts.GetMaps.ClearFilters(), clear.X + 8f, cy, 15f, c.AccentOn(c.Surface, UiContrastCheck.NormalText), FontFace.Text, FontWeight.SemiBold);
            Add(GetMapsHitKind.Clear, -1, clear);
        }

        private static string ModeButtonLabel(GetMapsViewModel m)
        {
            if (m.Mode == null) return Texts.GetMaps.ModeAll();
            for (int i = 0; i < m.Modes.Count; i++)
            {
                if (m.Modes[i].Mode == m.Mode) return m.Modes[i].Label.Value;
            }
            return m.Mode;
        }

        /// <summary>The track of the difficulty slider inside the last frame, from the left end to the right.</summary>
        public static int RatingAt(RectangleF track, float x) =>
            (int)Math.Round(Math.Clamp((x - track.X) / track.Width, 0f, 1f) * HighestRating / 2.0) * 2;

        private float DrawRange(UiPainter p, GetMapsViewModel m, float x)
        {
            var c = p.Skin.Colours;
            float cy = FilterTop + FilterHeight / 2f;
            float labelWidth = p.Measure(Texts.Common.ChartDifficulty(), 15f);
            var box = new RectangleF(x, FilterTop, labelWidth + 280f, FilterHeight);
            p.Panel(box, raised: true);
            p.TextMiddle(Texts.Common.ChartDifficulty(), box.X + 13f, cy, 15f, c.Muted);
            var track = new RectangleF(box.X + labelWidth + 32f, cy - 2f, 144f, 4f);
            p.Fill(track, c.Edge, 2f);
            float low = track.X + track.Width * m.Lowest / HighestRating, high = track.X + track.Width * m.Highest / HighestRating;
            p.Fill(new RectangleF(low, track.Y, Math.Max(0f, high - low), 4f), c.Accent, 2f);
            p.Circle(low, cy, 9f, c.Accent);
            p.Circle(high, cy, 9f, c.Accent);
            string value = m.RangeLine?.Value ?? Texts.GetMaps.RangeAny();
            Line(p, value, box.Right - track.Right - 22f, track.Right + 16f, cy, 14f, c.Text, FontFace.Mono, FontWeight.Medium);
            Add(GetMapsHitKind.Range, -1, new RectangleF(track.X - 10f, box.Y, track.Width + 20f, box.Height));
            Add(GetMapsHitKind.Lowest, -1, new RectangleF(low - 10f, cy - 10f, 20f, 20f));
            Add(GetMapsHitKind.Highest, -1, new RectangleF(high - 10f, cy - 10f, 20f, 20f));
            return box.Right;
        }

        private void DrawOpenPanel(UiPainter p, GetMapsViewModel m)
        {
            if (m.Panel == GetMapsPanel.Modes) DrawModes(p, m);
            else if (m.Panel == GetMapsPanel.Filters) DrawFilters(p, m);
        }

        private void DrawModes(UiPainter p, GetMapsViewModel m)
        {
            var c = p.Skin.Colours;
            // "All modes" and the mode of the whole keyboard stand alone; the key counts stand together in two columns.
            int alone = 0;
            while (alone < m.Modes.Count && (m.Modes[alone].Mode is not { } mode || MapCard.IsTyping(mode))) alone++;
            int keys = m.Modes.Count - alone;
            var box = new RectangleF(ContentLeft, FilterTop + FilterHeight + 6f, 380f,
                20f + alone * 40f + (keys > 0 ? 34f + (keys + 1) / 2 * 40f : 0f));
            Floating(p, box);
            Add(GetMapsHitKind.PanelArea, -1, box);

            float y = box.Y + 10f;
            for (int i = 0; i < m.Modes.Count; i++)
            {
                RectangleF row;
                if (i < alone)
                {
                    row = new RectangleF(box.X + 10f, y + i * 40f, box.Width - 20f, 38f);
                }
                else
                {
                    int at = i - alone;
                    float half = (box.Width - 26f) / 2f;
                    row = new RectangleF(box.X + 10f + at % 2 * (half + 6f), y + alone * 40f + 34f + at / 2 * 40f, half, 38f);
                }
                if (i == alone)
                {
                    p.Divider(box.X + 10f, y + alone * 40f + 4f, box.Width - 20f);
                    p.TextMiddle(Texts.GetMaps.ManiaHeading(), box.X + 22f, y + alone * 40f + 20f, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                }
                var choice = m.Modes[i];
                bool on = choice.Mode == m.Mode;
                if (on) p.Fill(row, c.Accent, 8f);
                else if (m.Hover is { } hover && row.Contains(hover)) p.Fill(row, c.AccentWash(c.Raised, 0.18f, c.Muted), 8f);
                var text = on ? c.OnAccent : c.Text;
                p.TextMiddle(choice.Label.Value, row.X + 12f, row.Y + 19f, 15f, text, FontFace.Text, FontWeight.SemiBold);
                Line(p, choice.Count.Value, row.Width - 90f, row.Right - 10f, row.Y + 19f, 14f, on ? c.OnAccent : c.Muted,
                    align: TextAlign.Right, role: UiTextRole.DropdownValue);
                Add(GetMapsHitKind.ModeChoice, i, row);
            }
        }

        private void DrawFilters(UiPainter p, GetMapsViewModel m)
        {
            var c = p.Skin.Colours;
            var rows = FilterRows(m.ManyModes, m.ManyGames);
            float right = ContentLeft + ContentWidth;
            var box = new RectangleF(right - 330f, FilterTop + FilterHeight + 6f, 330f, 20f + rows.Count * 44f);
            Floating(p, box);
            // Under its rows, so that a press between them does not count as one beside the list.
            Add(GetMapsHitKind.PanelArea, -1, box);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = new RectangleF(box.X + 10f, box.Y + 10f + i * 44f, box.Width - 20f, 42f);
                p.Panel(row, raised: true);
                float cy = row.Y + row.Height / 2f;
                switch (rows[i])
                {
                    case GetMapsFilter.Unowned:
                        CheckBox(p, row.X + 12f, cy, m.UnownedOnly);
                        p.TextMiddle(Texts.GetMaps.ShowUnownedOnly(), row.X + 40f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                        break;
                    case GetMapsFilter.Explicit:
                        p.TextMiddle(Texts.GetMaps.ShowExplicit(), row.X + 12f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                        p.Switch(new RectangleF(row.Right - 52f, cy - 11f, 40f, 22f), m.Explicit);
                        break;
                    default:
                        string label = rows[i] == GetMapsFilter.Length ? Texts.Common.SongLength()
                            : rows[i] == GetMapsFilter.Language ? Texts.GetMaps.LanguageFilter() : Texts.GetMaps.GameFilter();
                        float used = p.TextMiddle(label, row.X + 12f, cy, 15f, c.Muted);
                        Line(p, FilterValue(m, rows[i]), row.Width - used - 40f, row.Right - 12f, cy, 15f, c.Text, FontFace.Text,
                            FontWeight.SemiBold, TextAlign.Right, UiTextRole.DropdownValue);
                        break;
                }
                Add(GetMapsHitKind.FilterRow, (int)rows[i], row);
            }
        }

        private static string FilterValue(GetMapsViewModel m, GetMapsFilter filter) => filter switch
        {
            GetMapsFilter.Length => m.Length switch
            {
                1 => Texts.GetMaps.LengthShort(),
                2 => Texts.GetMaps.LengthMedium(),
                3 => Texts.GetMaps.LengthLong(),
                _ => Texts.GetMaps.ChoiceAny()
            },
            GetMapsFilter.Language => m.Language switch
            {
                1 => Texts.GetMaps.LanguageEnglish(),
                2 => Texts.GetMaps.LanguageJapanese(),
                3 => Texts.GetMaps.LanguageInstrumental(),
                4 => Texts.GetMaps.LanguageOther(),
                _ => Texts.GetMaps.ChoiceAny()
            },
            _ => m.Game == null ? Texts.GetMaps.ChoiceAny() : MapCard.GameName(m.Game)
        };

        private static void Floating(UiPainter p, RectangleF box)
        {
            var c = p.Skin.Colours;
            p.Shadow(box, 12f, 18f, 0.3f, 6f);
            p.Fill(box, c.Raised, 12f);
            p.Outline(box, 12f, 1f, c.Edge);
        }

        // ---------------------------------------------------------------- banner and chosen maps

        private void DrawBanner(UiPainter p, GetMapsViewModel m)
        {
            if (m.Banner == GetMapsBanner.None) return;
            var c = p.Skin.Colours;
            var box = new RectangleF(ContentLeft, ResultsTop, ContentWidth, BannerHeight);
            // All of them warn, except the one that says the refused downloads can go on.
            p.Outline(box, 10f, 2f, m.Banner == GetMapsBanner.DownloadsAgain ? c.Accent : c.Danger);
            float right = box.Right - 10f, cy = box.Y + box.Height / 2f;
            // Another try changes nothing for a game that is too old, and a wait the server asked for cannot be cut short.
            if (m.Banner == GetMapsBanner.GameTooOld)
                right = BannerButton(p, Texts.Common.OpenReleases(), right, cy, GetMapsButton.OpenReleases);
            else if (m.Banner != GetMapsBanner.ServerBusy)
                right = BannerButton(p, Texts.GetMaps.TryAgain(), right, cy, GetMapsButton.Retry);
            if (OffersFolder(m.Banner)) right = BannerButton(p, Texts.Common.OpenFolder(), right, cy, GetMapsButton.OpenFolder);
            string line = m.Banner switch
            {
                GetMapsBanner.DriveFull => Texts.GetMaps.DriveFull(),
                GetMapsBanner.CannotSave => Texts.GetMaps.CannotSave(),
                GetMapsBanner.DownloadsClosed => Texts.GetMaps.DownloadsClosed(),
                GetMapsBanner.ServerClosed => Texts.GetMaps.ServerClosedHeading(),
                GetMapsBanner.ServerUnreachable => Texts.GetMaps.UnreachableHeading(),
                GetMapsBanner.ServerBusy => Texts.GetMaps.ServerBusy(),
                GetMapsBanner.AnotherWindow => Texts.GetMaps.AnotherWindow(),
                GetMapsBanner.DailyLimit => Texts.GetMaps.DailyLimit(),
                GetMapsBanner.DownloadsAgain => Texts.GetMaps.RefusedDownloadsReady(),
                GetMapsBanner.GameTooOld => Texts.Common.GameTooOld(),
                _ => Texts.GetMaps.ConnectionLost()
            };
            Line(p, line, right - box.X - 30f, box.X + 16f, cy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold, role: UiTextRole.RowLabel);
        }

        /// <summary>Whether the warning offers the maps folder beside another try.</summary>
        public static bool OffersFolder(GetMapsBanner banner) => banner is GetMapsBanner.DriveFull or GetMapsBanner.CannotSave;

        /// <summary>The button of the line above the list at <paramref name="index"/>.</summary>
        public static GetMapsButton LineButton(GetMapsBanner banner, int index) =>
            OffersFolder(banner) && index == 0 ? GetMapsButton.OpenFolder
            : banner == GetMapsBanner.GameTooOld ? GetMapsButton.OpenReleases
            : GetMapsButton.Retry;

        private float BannerButton(UiPainter p, string label, float right, float cy, GetMapsButton button)
        {
            float width = p.Measure(label, 16f) + 30f;
            var rect = new RectangleF(right - width, cy - 17f, width, 34f);
            p.Button(rect, label);
            Add(GetMapsHitKind.Button, (int)button, rect);
            return rect.X - 10f;
        }

        private void DrawChosenBar(UiPainter p, GetMapsViewModel m)
        {
            if (m.Chosen.Count == 0 || m.ChosenLine == null) return;
            var c = p.Skin.Colours;
            var bar = new RectangleF(ShopPanel.X + 1f, Bottom - BulkHeight + 1f, ShopPanel.Width - 2f, BulkHeight - 2f);
            p.Fill(bar, c.Raised);
            p.Fill(new RectangleF(bar.X, bar.Y, bar.Width, 1f), c.Edge);
            float cy = bar.Y + bar.Height / 2f;
            float x = ContentLeft + 4f;
            x += p.TextMiddle(m.ChosenLine.Value, x, cy, 17f, c.Text, FontFace.Text, FontWeight.Bold) + 16f;

            float right = ContentLeft + ContentWidth;
            if (m.DownloadChosenLine is { } download)
            {
                float width = p.Measure(download.Value, 16f, FontFace.Text, FontWeight.SemiBold) + 36f;
                var rect = new RectangleF(right - width, cy - 20f, width, 40f);
                bool fits = m.ShortLine == null;
                if (fits) p.Button(rect, download.Value, primary: true);
                else
                {
                    p.Panel(rect);
                    p.TextMiddle(download.Value, rect.X + rect.Width / 2f, cy, 16f, c.Muted, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                }
                Add(GetMapsHitKind.Button, (int)GetMapsButton.DownloadChosen, rect);
                right = rect.X - 12f;
            }
            right = BarButton(p, Texts.GetMaps.ClearChosen(), right, cy, GetMapsButton.ClearChosen);
            if (m.ChooseAllLine is { } all) right = BarButton(p, all.Value, right, cy, GetMapsButton.ChooseAll);
            if (m.ShortLine is { } short_)
                Line(p, short_.Value, right - x, x, cy, 15f, Warning(p, c.Raised), FontFace.Text, FontWeight.SemiBold, role: UiTextRole.RowLabel);
        }

        private float BarButton(UiPainter p, string label, float right, float cy, GetMapsButton button)
        {
            float width = p.Measure(label, 16f) + 36f;
            var rect = new RectangleF(right - width, cy - 20f, width, 40f);
            p.Button(rect, label);
            Add(GetMapsHitKind.Button, (int)button, rect);
            return rect.X - 12f;
        }

        // ---------------------------------------------------------------- pages without the server

        private void DrawUnavailable(UiPainter p, GetMapsViewModel m)
        {
            var c = p.Skin.Colours;
            var panel = new RectangleF(ShopPanel.X, ShopPanel.Y, SideLeft + SideWidth - ShopPanel.X, ShopPanel.Height);
            p.Panel(panel);
            float cx = panel.X + panel.Width / 2f, cy = panel.Y + panel.Height / 2f - 60f;
            var (heading, hint) = m.Page switch
            {
                GetMapsPage.Closed => (Texts.GetMaps.ServerClosedHeading(), Texts.GetMaps.ServerClosedHint()),
                GetMapsPage.Offline => (Texts.GetMaps.OfflineHeading(), Texts.GetMaps.OfflineHint()),
                GetMapsPage.GameTooOld => (Texts.Common.GameTooOld(), Texts.Common.GameTooOldHint()),
                _ => (Texts.GetMaps.UnreachableHeading(), Texts.GetMaps.UnreachableHint())
            };
            p.TextMiddle(heading, cx, cy - 40f, 30f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
            p.TextMiddle(hint, cx, cy + 4f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
            p.TextMiddle(Texts.GetMaps.OwnMapsUnaffected(), cx, cy + 32f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);

            var main = StateButton(m.Page, 0);
            string label = main == GetMapsButton.OpenReleases ? Texts.Common.OpenReleases() : Texts.GetMaps.TryAgain();
            float first = p.Measure(label, 16f, FontFace.Text, FontWeight.SemiBold) + 56f;
            float second = p.Measure(Texts.GetMaps.PlayOwnMaps(), 16f) + 56f;
            float left = cx - (first + second + 14f) / 2f;
            var mend = new RectangleF(left, cy + 66f, first, 44f);
            var play = new RectangleF(mend.Right + 14f, cy + 66f, second, 44f);
            p.Button(mend, label, primary: true);
            p.Button(play, Texts.GetMaps.PlayOwnMaps());
            Add(GetMapsHitKind.Button, (int)main, mend);
            Add(GetMapsHitKind.Button, (int)GetMapsButton.PlayOwn, play);
        }

        // ---------------------------------------------------------------- key hints

        private static void DrawHints(UiPainter p, GetMapsViewModel m)
        {
            float cy = Height - 29f, x = ShopPanel.X;
            var colour = p.OnBackdropMuted;
            x += p.KeyHint(x, cy, "Enter", Texts.GetMaps.DownloadOrPlayHint(), colour) + 24f;
            x += p.KeyHint(x, cy, "Space", Texts.GetMaps.PreviewHint(), colour) + 24f;
            x += p.KeyHint(x, cy, "Shift+Enter", Texts.GetMaps.ChooseHint(), colour) + 24f;
            if (m.Chosen.Count > 0) x += p.KeyHint(x, cy, "Ctrl+Enter", Texts.GetMaps.DownloadChosenHint(), colour) + 24f;
            p.KeyHint(x, cy, "Esc", Texts.Common.LeaveScreen(), colour);
        }

        // ---------------------------------------------------------------- small shapes

        // The skin's warning colour, darkened or lightened where it would not be read on the surface.
        private static Colour4 Warning(UiPainter p, Colour4 surface) =>
            UiColourMath.ReadableOn(p.Skin.Colours.Danger, UiContrastCheck.NormalText, surface);

        // A line cut to its room, drawn once the painter's priority allows; returns its width, 0 while it is not ready.
        private static float Line(UiPainter p, string text, float room, float x, float cy, float size, Colour4 colour,
            FontFace face = FontFace.Text, FontWeight weight = FontWeight.Regular, TextAlign align = TextAlign.Left,
            UiTextRole role = UiTextRole.Text) =>
            p.FittedGlyph(text, room, size, face, weight, role) is { } glyph
                ? p.DrawGlyph(glyph, x, cy, UiPainter.TextAnchor.CapitalsMiddle, colour, align)
                : 0f;

        // A line drawn once it is ready and not measured before: the width of one that is not ready costs a layout pass in the
        // draw call. Returns its width, 0 while it is not ready.
        private static float Ready(UiPainter p, string text, float x, float cy, float size, Colour4 colour, FontFace face,
            FontWeight weight, TextAlign align = TextAlign.Left) =>
            p.GlyphOf(text, size, face, weight) is { } glyph
                ? p.DrawGlyph(glyph, x, cy, UiPainter.TextAnchor.CapitalsMiddle, colour, align)
                : 0f;

        private static void Scrollbar(UiPainter p, RectangleF track, float scroll, float content)
        {
            if (content <= track.Height) return;
            var c = p.Skin.Colours;
            p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), c.Surface), 2f);
            float thumb = Math.Clamp(track.Height * track.Height / content, 28f, track.Height);
            p.Fill(new RectangleF(track.X, track.Y + (track.Height - thumb) * Math.Clamp(scroll / (content - track.Height), 0f, 1f),
                track.Width, thumb), c.Muted, 2f);
        }

        private static void Arrow(UiPainter p, float cx, float cy, bool up, Colour4 colour)
        {
            float tip = up ? -6f : 6f;
            p.Capsule(new Vector2(cx, cy - tip), new Vector2(cx, cy + tip), 2f, colour);
            p.Capsule(new Vector2(cx - 4f, cy + tip * 0.3f), new Vector2(cx, cy + tip), 2f, colour);
            p.Capsule(new Vector2(cx + 4f, cy + tip * 0.3f), new Vector2(cx, cy + tip), 2f, colour);
        }

        private static void Tick(UiPainter p, float cx, float cy, Colour4 colour)
        {
            p.Capsule(new Vector2(cx - 6f, cy), new Vector2(cx - 2f, cy + 5f), 2.4f, colour);
            p.Capsule(new Vector2(cx - 2f, cy + 5f), new Vector2(cx + 7f, cy - 5f), 2.4f, colour);
        }

        private static void Cross(UiPainter p, float cx, float cy, Colour4 colour)
        {
            p.Capsule(new Vector2(cx - 5f, cy - 5f), new Vector2(cx + 5f, cy + 5f), 2.2f, colour);
            p.Capsule(new Vector2(cx - 5f, cy + 5f), new Vector2(cx + 5f, cy - 5f), 2.2f, colour);
        }

        private static void DownArrow(UiPainter p, float cx, float cy, Colour4 colour)
        {
            p.Capsule(new Vector2(cx, cy - 7f), new Vector2(cx, cy + 2f), 2f, colour);
            p.Capsule(new Vector2(cx - 4f, cy - 2f), new Vector2(cx, cy + 2f), 2f, colour);
            p.Capsule(new Vector2(cx + 4f, cy - 2f), new Vector2(cx, cy + 2f), 2f, colour);
            p.Capsule(new Vector2(cx - 7f, cy + 7f), new Vector2(cx + 7f, cy + 7f), 2f, colour);
        }

        private static void CheckBox(UiPainter p, float x, float cy, bool on)
        {
            var c = p.Skin.Colours;
            var box = new RectangleF(x, cy - 10f, 20f, 20f);
            if (on)
            {
                p.Fill(box, c.Accent, 5f);
                Tick(p, box.X + 10f, cy, c.OnAccent);
            }
            else
            {
                p.Outline(box, 5f, 2f, c.Muted);
            }
        }
    }
}
