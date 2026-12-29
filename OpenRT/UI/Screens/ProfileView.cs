using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>A clickable part of the profile page.</summary>
    public enum ProfileHitKind
    {
        /// <summary>A menu rail entry; the index is its position in the rail.</summary>
        Rail,

        /// <summary>A mode tab; the index is its position.</summary>
        Mode,

        /// <summary>The arrows beside mode tabs that do not all fit; the index is -1 or 1.</summary>
        ModeStep,

        /// <summary>A part of the header player; the index is its <see cref="MusicPlayerAction"/>.</summary>
        Player,
        Picture,

        /// <summary>A row of the top plays; the index is its place.</summary>
        PlayRow,

        /// <summary>A button of the period the graphs look at; the index is its <see cref="ProfilePeriod"/>.</summary>
        Period,

        /// <summary>A button of what the graph over time shows; the index is its <see cref="ProfileMeasure"/>.</summary>
        Measure,
        MainChart,
        Dots,
        Calendar,

        /// <summary>A button of the overview or of the list; the index is its <see cref="ProfileTab"/>.</summary>
        View,
        Grade,
        Speed,
        Mods,
        Clear,
        Search,
        BestOnly,

        /// <summary>A column name of the list; the index is its <see cref="ProfileSort"/>.</summary>
        Sort,

        /// <summary>A row of the list and its two buttons; the index is the row.</summary>
        Row,
        RowWatch,
        RowChart,
        SeeAll,
        FindChart,
        Retry
    }

    public readonly record struct ProfileHit(ProfileHitKind Kind, int Index, RectangleF Rect);

    /// <summary>Everything one frame of the profile page shows.</summary>
    public sealed record ProfileScene
    {
        public ProfilePlayerIdentity Player { get; init; } = ProfilePlayerIdentity.Default;
        public IReadOnlyList<ProfileModeTab> Tabs { get; init; } = Array.Empty<ProfileModeTab>();
        public int ActiveTab { get; init; }
        public ProfileLoadState LoadState { get; init; } = ProfileLoadState.Loading;
        public ProfileModeSummary? Summary { get; init; }
        public float Scroll { get; init; }
        public int SelectedPlay { get; init; }
        public ProfileTab View { get; init; }
        public ProfileFilter Filter { get; init; } = new(ProfilePeriod.Quarter);
        public ProfileListing Listing { get; init; } = ProfileListing.Default;
        public float ListScroll { get; init; }
        public int SelectedRow { get; init; }

        /// <summary>The row button that has the keyboard focus, or null.</summary>
        public ProfileHitKind? ActionFocus { get; init; }

        /// <summary>What the graphs show; null draws them without points.</summary>
        public ProfileInsights? Insights { get; init; }

        /// <summary>The point read out of the graph over time and of the dots, or -1.</summary>
        public int MainTip { get; init; } = -1;

        public int DotTip { get; init; } = -1;

        /// <summary>The day read out of the calendar, or null.</summary>
        public DateOnly? DayTip { get; init; }

        public ProfileMeasure Measure { get; init; }
        /// <summary>The time zone of the player, for the month they started in.</summary>
        public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Utc;

        public NowPlaying? NowPlaying { get; init; }
        public MusicPlayerPointer PlayerPointer { get; init; }
        public MenuRailStyle RailStyle { get; init; } = MenuRailStyle.IconsAndLabels;

        /// <summary>The rail entry whose name shows beside it, or -1.</summary>
        public int RailTooltip { get; init; } = -1;

        public string ModeLabel => ActiveTab >= 0 && ActiveTab < Tabs.Count ? Tabs[ActiveTab].Label : "";
    }

    /// <summary>
    /// Draws the profile page on a 1920 by 1080 canvas: the menu rail, the header with the mode tabs and the player, the
    /// player's card at the left and the plays at the right. An instance keeps the player's text, so keep one per page.
    /// </summary>
    public sealed partial class ProfileView
    {
        public const float Width = 1920f, Height = 1080f;
        public const float PlayRowPitch = 56f;

        public static readonly RectangleF IdentityPanel = new(116f, 88f, 408f, 966f);
        public static readonly RectangleF BodyArea = new(548f, 88f, 1340f, 966f);
        public static readonly RectangleF TopPlaysPanel = new(1286f, 822f, 602f, 232f);
        public static readonly RectangleF TopPlaysArea = new(1300f, 872f, 576f, 168f);

        private const float HeaderHeight = 64f;
        private const float PlayerWidth = 470f;
        private const float TabHeight = 36f, TabGap = 8f, StepWidth = 32f;

        private readonly MusicPlayerBar playerBar = new();

        public static float MaxTopScroll(int plays) => Math.Max(0f, plays * PlayRowPitch - TopPlaysArea.Height);

        /// <summary>The page's background, the one place that decides how it reaches the window's edges.</summary>
        private static void DrawBackground(UiPainter p, string? backdrop)
        {
            p.FillScreen(p.Skin.Colours.Background);
            p.Backdrop(backdrop);
        }

        /// <summary>Draws the page and returns what can be clicked, the most specific part last.</summary>
        public List<ProfileHit> Draw(UiPainter p, ProfileScene scene, string? backdrop = null)
        {
            ArgumentNullException.ThrowIfNull(p);
            ArgumentNullException.ThrowIfNull(scene);
            var hits = new List<ProfileHit>(48);
            DrawBackground(p, backdrop);
            DrawHeader(p, scene, hits);
            DrawIdentity(p, scene, hits);
            DrawBody(p, scene, hits);
            if (scene.View == ProfileTab.Overview) DrawTips(p, scene);
            else DrawActionTip(p, scene, hits);

            MenuRail.Draw(p, Height, scene.RailStyle, RailDestination.Profile);
            for (int i = 0; i < MenuRail.Entries.Count; i++)
                hits.Add(new ProfileHit(ProfileHitKind.Rail, i, MenuRail.EntryRect(i, scene.RailStyle, Height)));
            if (scene.RailStyle == MenuRailStyle.IconsOnly && scene.RailTooltip >= 0) MenuRail.DrawTooltip(p, scene.RailTooltip, Height);
            return hits;
        }

        // ---------------------------------------------------------------- header

        private void DrawHeader(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var bar = p.ToScreenEdges(new RectangleF(MenuRail.Width, 0f, Width - MenuRail.Width, HeaderHeight));
            p.Shadow(new RectangleF(bar.X, bar.Bottom - 2f, bar.Width, 4f), 0f, 10f, 0.14f, 3f);
            p.Fill(bar, c.Surface);
            p.Fill(new RectangleF(bar.X, bar.Bottom - 1f, bar.Width, 1f), c.Edge);

            float cy = HeaderHeight / 2f;
            float x = bar.X + 24f;
            x += p.TextMiddle(Texts.Common.ProfileScreen(), x, cy, 24f, c.Text, FontFace.Display, FontWeight.Bold) + 28f;

            var player = new RectangleF(Width - 24f - PlayerWidth, (HeaderHeight - MusicPlayerBar.Height) / 2f, PlayerWidth, MusicPlayerBar.Height);
            DrawTabs(p, scene, x, player.X - 24f, hits);
            if (scene.NowPlaying is { } model)
            {
                foreach (var hit in playerBar.Draw(p, player, model, scene.PlayerPointer))
                    hits.Add(new ProfileHit(ProfileHitKind.Player, (int)hit.Action, hit.Rect));
            }
        }

        // Tabs that do not all fit are shown as a run around the mode shown, with an arrow at each end to step on.
        private static void DrawTabs(UiPainter p, ProfileScene scene, float left, float right, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            int count = scene.Tabs.Count;
            if (count == 0) return;
            var widths = new float[count];
            float total = -TabGap;
            for (int i = 0; i < count; i++)
            {
                widths[i] = MathF.Ceiling(p.Measure(scene.Tabs[i].Label, 15f, FontFace.Text, FontWeight.SemiBold) + 28f);
                total += widths[i] + TabGap;
            }

            int active = Math.Clamp(scene.ActiveTab, 0, count - 1);
            int first = 0, last = count - 1;
            bool overflow = total > right - left;
            if (overflow)
            {
                float room = right - left - (StepWidth + TabGap) * 2f - widths[active];
                first = last = active;
                while (true)
                {
                    bool grew = false;
                    if (last + 1 < count && widths[last + 1] + TabGap <= room) { room -= widths[++last] + TabGap; grew = true; }
                    if (first > 0 && widths[first - 1] + TabGap <= room) { room -= widths[--first] + TabGap; grew = true; }
                    if (!grew) break;
                }
            }

            float y = (HeaderHeight - TabHeight) / 2f;
            float radius = p.Skin.Shape.Style == SurfaceStyle.Hairline ? MathF.Min(4f, p.Skin.Shape.Radius) : 8f;
            float x = left;

            void Step(int direction)
            {
                var r = new RectangleF(x, y, StepWidth, TabHeight);
                p.Fill(r, c.Raised, radius);
                p.Outline(r, radius, 1f, c.Edge);
                float mid = r.X + r.Width / 2f, tip = mid + 5f * direction, back = mid - 4f * direction;
                p.Triangle(new Vector2(tip, r.Y + 18f), new Vector2(back, r.Y + 11f), new Vector2(back, r.Y + 25f), c.Text);
                hits.Add(new ProfileHit(ProfileHitKind.ModeStep, direction, r));
                x += StepWidth + TabGap;
            }

            if (overflow) Step(-1);
            for (int i = first; i <= last; i++)
            {
                var r = new RectangleF(x, y, widths[i], TabHeight);
                bool on = i == active;
                p.Fill(r, on ? c.Accent : c.Raised, radius);
                if (!on) p.Outline(r, radius, 1f, c.Edge);
                p.TextMiddle(scene.Tabs[i].Label, r.X + r.Width / 2f, r.Y + r.Height / 2f, 15f, on ? c.OnAccent : c.Text,
                    FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits.Add(new ProfileHit(ProfileHitKind.Mode, i, r));
                x += widths[i] + TabGap;
            }
            if (overflow) Step(1);
        }

        // ---------------------------------------------------------------- the player's card

        private static void DrawIdentity(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = IdentityPanel;
            p.Panel(panel);
            float left = panel.X + 24f, right = panel.Right - 24f, width = right - left;

            string name = scene.Player.EffectiveName;
            var face = new RectangleF(left, panel.Y + 24f, 112f, 112f);
            p.PlayerAvatar(face, name, scene.Player.AvatarPath, scene.Player.AvatarWriteTicks, MathF.Min(18f, p.Skin.Shape.Radius * 1.5f));
            hits.Add(new ProfileHit(ProfileHitKind.Picture, -1, face));

            float nameX = face.Right + 18f, nameWidth = right - nameX;
            if (p.FittedGlyph(name, nameWidth, 28f, FontFace.Display, FontWeight.Bold, UiTextRole.Text) is { } glyph)
                p.DrawGlyph(glyph, nameX, face.Y + 8f, UiPainter.TextAnchor.Top, c.Text);
            if (scene.Summary?.PlayingSinceUtc is DateTime since)
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(since, DateTimeKind.Utc), scene.Zone);
                p.Text(p.Fit(Texts.Profile.FirstPlayDate(TextNames.MonthAndYear(local)), nameWidth, 15f), nameX, face.Y + 46f, 15f, c.Muted);
            }
            float changeWidth = MathF.Min(nameWidth, MathF.Ceiling(p.Measure(Texts.Profile.ChoosePicture(), 15f, FontFace.Text, FontWeight.SemiBold) + 30f));
            var change = new RectangleF(nameX, face.Bottom - 40f, changeWidth, 36f);
            p.Button(change, Texts.Profile.ChoosePicture());
            hits.Add(new ProfileHit(ProfileHitKind.Picture, -1, change));

            float y = face.Bottom + 24f;
            if (scene.Player.IsSignedIn)
            {
                float badgeY = face.Bottom + 14f;
                const float badgeH = 26f;
                Colour4 under = p.Skin.Shape.Style == SurfaceStyle.Hairline ? c.Background : c.Surface;
                Colour4 emerald = Colour4.FromHex("#10B981");
                Colour4 pillBg = UiPainter.Over(emerald.MultiplyAlpha(0.14f), under);
                Colour4 pillFg = UiColourMath.ReadableOn(emerald, UiContrastCheck.NormalText, pillBg);
                Colour4 dotCol = UiColourMath.ReadableOn(emerald, UiContrastCheck.LargeTextAndShapes, pillBg);

                string signedInText = p.Fit(Texts.Account.SignedIn(), MathF.Max(0f, width - 36f), 14f, FontFace.Text, FontWeight.SemiBold);
                float labelW = p.Measure(signedInText, 14f, FontFace.Text, FontWeight.SemiBold);
                float pillW = MathF.Min(width, 24f + labelW + 12f);
                float pillRadius = p.Skin.Shape.Style == SurfaceStyle.Hairline ? p.Skin.Shape.Radius : badgeH / 2f;
                var pillRect = new RectangleF(left, badgeY, pillW, badgeH);
                p.Fill(pillRect, pillBg, pillRadius);
                if (p.Skin.Shape.Style == SurfaceStyle.Hairline) p.Outline(pillRect, pillRadius, 1f, dotCol);
                p.Circle(pillRect.X + 13.5f, badgeY + badgeH / 2f, 3.5f, dotCol);
                p.TextMiddle(signedInText, pillRect.X + 24f, badgeY + badgeH / 2f, 14f, pillFg, FontFace.Text, FontWeight.SemiBold);

                if (scene.Player.DistinctLocalProfileName is { } localName)
                {
                    float tagX = pillRect.Right + 10f;
                    float tagRoom = right - tagX;
                    if (tagRoom >= 48f)
                    {
                        string localText = p.Fit(Texts.Profile.LocalProfileTag(localName), tagRoom, 14f);
                        p.TextMiddle(localText, tagX, badgeY + badgeH / 2f, 14f, c.Muted);
                    }
                }
                y = badgeY + badgeH + 18f;
            }
            if (scene.LoadState == ProfileLoadState.Loading)
            {
                p.Skeleton(new RectangleF(left, y, width * 0.5f, 16f));
                p.Skeleton(new RectangleF(left, y + 26f, width * 0.7f, 50f));
                p.Skeleton(new RectangleF(left, y + 112f, width, 130f));
                for (int i = 0; i < 7; i++) p.Skeleton(new RectangleF(left, y + 300f + i * 44f, width, 30f));
                return;
            }

            var summary = scene.Summary;
            p.Text(Texts.Profile.PlayerRating(), left, y, 15f, c.Muted, FontFace.Text, FontWeight.Medium);
            float chip = p.Measure(scene.ModeLabel, 14f, FontFace.Text, FontWeight.SemiBold) + 26f * 0.9f;
            p.Chip(scene.ModeLabel, right - chip, y - 4f, 26f, c.Text, c.Raised);
            if (summary is { HasOverallRating: true })
                p.Number(summary.FormattedOverallRating, left, y + 24f, 48f, c.Text, FontWeight.Bold);
            else
                p.Text(Texts.Common.RatingMissing(), left, y + 30f, 40f, c.Muted, FontFace.Display, FontWeight.SemiBold);

            if (scene.Insights?.RatingChange is double moved)
            {
                float tipY = y + 84f, way = moved < 0 ? -1f : 1f;
                p.Triangle(new Vector2(left, tipY + 9f + 5f * way), new Vector2(left + 12f, tipY + 9f + 5f * way), new Vector2(left + 6f, tipY + 9f - 5f * way), c.Text);
                float width2 = p.Number(Math.Abs(moved).ToString("0.00", CultureInfo.InvariantCulture), left + 18f, tipY, 15f, c.Text, FontWeight.Bold);
                p.Text(moved < 0 ? Texts.Profile.RatingRecentLoss(ProfileInsights.DeltaDays) : Texts.Profile.RatingRecentGain(ProfileInsights.DeltaDays),
                    left + 26f + width2, tipY, 15f, c.Muted);
            }

            float stats = y + 112f;
            p.Divider(left, stats, width);
            string plays = summary?.TotalPlays.ToString("N0", CultureInfo.InvariantCulture) ?? "--";
            var insights = scene.Insights;
            DrawStat(p, left, stats + 16f, Texts.Profile.TotalPlays(), plays);
            DrawStat(p, left + width / 2f, stats + 16f, Texts.Profile.TotalTime(), Duration(insights?.SecondsPlayed));
            DrawStat(p, left, stats + 70f, Texts.Profile.AverageAccuracy(), Percent(summary?.AverageAccuracy));
            DrawStat(p, left + width / 2f, stats + 70f, Texts.Profile.HighestAccuracy(), Percent(summary?.BestAccuracy));
            DrawStat(p, left, stats + 124f, Texts.Profile.NoMissPlays(), insights?.FullCombos.ToString("N0", CultureInfo.InvariantCulture) ?? "--");
            p.Divider(left, stats + 180f, width);

            DrawSkillsets(p, scene, left, stats + 198f, width);
        }

        private static string Duration(double? seconds)
        {
            if (seconds is not double s || !double.IsFinite(s) || s < 0.0) return "--";
            int minutes = (int)Math.Round(s / 60.0);
            return minutes < 60 ? Texts.Profile.DurationMinutes(minutes) : Texts.Profile.DurationHours(minutes / 60, minutes % 60);
        }

        private static string Percent(double? value) => value is double v ? Texts.Common.PercentValue(Number(v)) : "--";

        private static void DrawStat(UiPainter p, float x, float y, string label, string value)
        {
            var c = p.Skin.Colours;
            p.Number(value, x, y, 22f, c.Text, FontWeight.SemiBold);
            p.Text(label, x, y + 28f, 14f, c.Muted, FontFace.Text, FontWeight.Medium);
        }

        private static void DrawSkillsets(UiPainter p, ProfileScene scene, float left, float top, float width)
        {
            var c = p.Skin.Colours;
            p.Text(Texts.Profile.PatternRatings(), left, top, 18f, c.Text, FontFace.Display, FontWeight.Bold);
            if (scene.Summary is not { } summary) return;
            if (summary.Skillsets.Count == 0)
            {
                string first = summary.Keymode.Mode == GameMode.Vsrg ? Texts.Profile.PatternRatingsEmpty() : Texts.Profile.PatternRatingsUnavailable();
                p.Text(first, left, top + 34f, 15f, c.Muted);
                if (summary.Keymode.Mode != GameMode.Vsrg) p.Text(Texts.Profile.PatternRatingsUnavailableHint(), left, top + 56f, 15f, c.Muted);
                return;
            }

            var track = UiPainter.Over(c.Text.MultiplyAlpha(0.12f), c.Surface);
            var fill = c.AccentOn(c.Surface);
            float y = top + 34f;
            foreach (var bar in summary.Skillsets)
            {
                p.Text(TextNames.Pattern(bar.Label), left, y, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                p.Number(bar.FormattedValue, left + width, y, 15f, bar.HasValue ? c.Text : c.Muted, FontWeight.SemiBold, TextAlign.Right);
                p.Bar(new RectangleF(left, y + 24f, width, 8f), (float)bar.FillFraction, bar.HasValue ? fill : track, track);
                y += 44f;
            }
        }

        // ---------------------------------------------------------------- plays

        private void DrawBody(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            mainPoints = Array.Empty<Vector2>();
            dotPoints = Array.Empty<Vector2>();
            float cx = BodyArea.X + BodyArea.Width / 2f, cy = BodyArea.Y + BodyArea.Height / 2f;

            if (scene.LoadState == ProfileLoadState.Loading)
            {
                DrawGraphSkeletons(p);
                return;
            }
            if (scene.LoadState == ProfileLoadState.Error || scene.Summary is not { } summary)
            {
                p.Panel(BodyArea);
                p.TextMiddle(Texts.Profile.FiguresUnreadable(), cx, cy - 56f, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
                p.TextMiddle(Texts.Profile.FiguresUnreadableHint(), cx, cy - 18f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                hits.Add(new ProfileHit(ProfileHitKind.Retry, -1, CentredButton(p, Texts.Profile.ReloadPage(), cx, cy + 20f)));
                return;
            }
            if (!summary.HasPlays)
            {
                p.Panel(BodyArea);
                p.TextMiddle(Texts.Profile.ModeEmpty(scene.ModeLabel), cx, cy - 56f, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
                p.TextMiddle(Texts.Profile.ModeEmptyHint(), cx, cy - 18f, 17f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                hits.Add(new ProfileHit(ProfileHitKind.FindChart, -1, CentredButton(p, Texts.Profile.ChooseChart(scene.ModeLabel), cx, cy + 20f)));
                return;
            }

            DrawTools(p, scene, hits);
            if (scene.View == ProfileTab.Plays)
            {
                DrawList(p, scene, hits);
                return;
            }
            DrawMainGraph(p, scene, hits);
            DrawDots(p, scene, hits);
            DrawDays(p, scene, hits);
            DrawTopPlays(p, scene, hits);
        }

        private static void DrawTopPlays(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = TopPlaysPanel;
            p.Panel(panel);
            p.Text(Texts.Profile.HighestPlaysHeading(), panel.X + 22f, panel.Y + 18f, 18f, c.Text, FontFace.Display, FontWeight.Bold);
            var best = scene.Insights?.Top ?? Array.Empty<ProfilePlay>();
            int count = best.Count;
            string all = Texts.Profile.OpenPlayTable();
            float width = MathF.Ceiling(p.Measure(all, 15f, FontFace.Text, FontWeight.SemiBold) + 26f);
            var more = new RectangleF(panel.Right - 16f - width, panel.Y + 10f, width, 32f);
            p.Fill(more, c.Raised, 8f);
            p.Outline(more, 8f, 1f, c.Edge);
            p.TextMiddle(all, more.X + more.Width / 2f, more.Y + 16f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            hits.Add(new ProfileHit(ProfileHitKind.SeeAll, -1, more));

            var area = TopPlaysArea;
            if (count == 0 && scene.Insights != null)
                p.TextMiddle(scene.Filter.Narrows ? Texts.Profile.FilteredEmpty() : Texts.Profile.PeriodEmpty(),
                    area.X + area.Width / 2f, area.Y + area.Height / 2f, 16f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
            float scroll = Math.Clamp(scene.Scroll, 0f, MaxTopScroll(count));
            p.Renderer.PushScissor(area);
            for (int i = 0; i < count; i++)
            {
                float top = area.Y + i * PlayRowPitch - scroll;
                if (top + PlayRowPitch <= area.Y) continue;
                if (top >= area.Bottom) break;
                var row = new RectangleF(area.X, top, area.Width - 12f, PlayRowPitch - 4f);
                DrawPlayRow(p, scene.Insights!, best[i], i == scene.SelectedPlay, row);
                // Clicks outside the list's area belong to whatever is drawn there.
                float shownTop = MathF.Max(row.Y, area.Y), shownBottom = MathF.Min(row.Bottom, area.Bottom);
                if (shownBottom > shownTop)
                    hits.Add(new ProfileHit(ProfileHitKind.PlayRow, i, new RectangleF(row.X, shownTop, row.Width, shownBottom - shownTop)));
            }
            p.Renderer.PopScissor();
            Scrollbar(p, new RectangleF(area.Right - 4f, area.Y, 4f, area.Height), scroll, count * PlayRowPitch);
        }

        private static RectangleF CentredButton(UiPainter p, string label, float cx, float top)
        {
            float width = MathF.Max(136f, MathF.Ceiling(p.Measure(label, 16f, FontFace.Text, FontWeight.SemiBold) + 48f));
            var r = new RectangleF(MathF.Round(cx - width / 2f), top, width, 44f);
            p.Button(r, label, primary: true);
            return r;
        }

        private static void Scrollbar(UiPainter p, RectangleF track, float scroll, float content)
        {
            if (content <= track.Height) return;
            var c = p.Skin.Colours;
            p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), c.Surface), 2f);
            float thumb = Math.Clamp(track.Height * track.Height / content, 28f, track.Height);
            p.Fill(new RectangleF(track.X, track.Y + (track.Height - thumb) * (scroll / (content - track.Height)), track.Width, thumb), c.Muted, 2f);
        }

        private static void DrawGrade(UiPainter p, string grade, float x, float cy)
        {
            var c = p.Skin.Colours;
            var r = new RectangleF(x, cy - 19f, 38f, 38f);
            bool top = grade is "SS" or "S";
            p.Fill(r, top ? c.Accent : UiPainter.Over(c.Text.MultiplyAlpha(0.09f), c.Surface), MathF.Min(8f, p.Skin.Shape.Radius));
            p.TextMiddle(TextNames.Grade(grade), r.X + r.Width / 2f, cy, 17f, top ? c.OnAccent : c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
        }

        private static void DrawPlayRow(UiPainter p, ProfileInsights insights, ProfilePlay play, bool selected, RectangleF rect)
        {
            var c = p.Skin.Colours;
            float cy = rect.Y + rect.Height / 2f, radius = MathF.Min(10f, p.Skin.Shape.Radius);
            var under = selected ? c.Raised : c.Surface;
            p.Fill(rect, under, radius);
            p.Outline(rect, radius, 1f, selected ? c.Accent : c.Edge);
            DrawGrade(p, play.Grade, rect.X + 8f, cy);

            float right = rect.Right - 12f;
            string rating = play.Rating is double value ? Texts.Common.RatingValue(Number(value)) : Texts.Common.RatingMissing();
            p.TextMiddle(rating, right, cy, 16f, play.Rating != null ? c.Text : c.Muted,
                p.Skin.Type.NumberFace, FontWeight.Bold, TextAlign.Right, tabular: true);
            p.TextMiddle(PlayAccuracy(play), right - 98f, cy, 15f, c.Text, p.Skin.Type.NumberFace, FontWeight.SemiBold, TextAlign.Right, tabular: true);

            float titleX = rect.X + 58f, titleWidth = right - 178f - titleX;
            string chart = play.Level.Length > 0 ? $"{play.Title} [{play.Level}]" : play.Title;
            if (p.FittedGlyph(chart, titleWidth, 16f, FontFace.Text, FontWeight.SemiBold, UiTextRole.Text) is { } title)
                p.DrawGlyph(title, titleX, rect.Y + 5f, UiPainter.TextAnchor.Top, c.Text);
            string speed = Texts.Common.SpeedFactor(play.Rate.ToString("0.00", CultureInfo.InvariantCulture));
            string mods = play.Mods.Value.Length > 0 ? $" · {play.Mods.Value}" : "";
            string rules = play.Rules != null ? $" · {play.Rules.Value}" : "";
            string reading = play.IsEarlierReading ? $" · {Texts.Profile.EarlierReading()}" : "";
            p.Text(p.Fit($"{When(play, insights)} · {speed}{rules}{mods}{reading}", titleWidth, 14f), titleX, rect.Y + 28f, 14f, c.Muted);
        }
    }
}
