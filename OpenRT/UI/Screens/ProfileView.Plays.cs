using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    // The row of choices over the plays, and the list of all plays. Only the rows in view are drawn.
    public sealed partial class ProfileView
    {
        public const float RowPitch = 60f;
        private const float RowHeight = 56f;

        public static readonly RectangleF PlaysPanel = new(548f, 146f, 1340f, 908f);
        public static readonly RectangleF ListArea = new(560f, 258f, 1312f, 786f);

        // Columns of the list, from the left edge of a row: the right edge of a number, or the left edge of a name.
        private const float GradeLeft = 8f, TitleLeft = 58f, TitleWidth = 400f;
        private const float DifficultyRight = 560f, SpeedRight = 670f, AccuracyRight = 776f, MissesRight = 880f;
        private const float TimingRight = 1000f, RatingRight = 1082f, PlayedRight = 1208f;
        private const float WatchLeft = 1216f, ChartLeft = 1258f, ActionSize = 40f;

        private static readonly (ProfileSort Sort, float Left, float Width)[] Columns =
        {
            (ProfileSort.Grade, 0f, TitleLeft - 4f),
            (ProfileSort.Title, TitleLeft, TitleWidth),
            (ProfileSort.Difficulty, DifficultyRight - 96f, 96f),
            (ProfileSort.Speed, SpeedRight - 80f, 80f),
            (ProfileSort.Accuracy, AccuracyRight - 96f, 96f),
            (ProfileSort.Misses, MissesRight - 90f, 90f),
            (ProfileSort.Timing, TimingRight - 96f, 96f),
            (ProfileSort.Rating, RatingRight - 74f, 74f),
            (ProfileSort.Date, PlayedRight - 92f, 92f)
        };

        private static string ColumnLabel(ProfileSort sort) => sort switch
        {
            ProfileSort.Grade => Texts.Profile.GradeHeading(),
            ProfileSort.Title => Texts.Common.SongHeading(),
            ProfileSort.Difficulty => Texts.Common.ChartDifficulty(),
            ProfileSort.Speed => Texts.Profile.SpeedHeading(),
            ProfileSort.Accuracy => Texts.Common.HitAccuracy(),
            ProfileSort.Misses => Texts.Profile.MissesHeading(),
            ProfileSort.Timing => Texts.Profile.TimingHeading(),
            ProfileSort.Rating => Texts.Profile.RatingHeading(),
            _ => Texts.Profile.DateHeading()
        };

        private static void DrawTools(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            float x = BodyArea.X;
            x = Choice(p, x, Texts.Profile.ShowGraphs(), scene.View == ProfileTab.Overview, ProfileHitKind.View, (int)ProfileTab.Overview, hits) + 8f;
            x = Choice(p, x, Texts.Profile.ShowPlayTable(), scene.View == ProfileTab.Plays, ProfileHitKind.View, (int)ProfileTab.Plays, hits) + 12f;
            p.Fill(new RectangleF(x, ToolsTop + 6f, 1f, ToolHeight - 12f), c.Edge);
            x += 13f;
            foreach (var period in Periods)
                x = Choice(p, x, PeriodLabel(period), scene.Filter.Period == period, ProfileHitKind.Period, (int)period, hits) + 8f;
            x += 4f;
            p.Fill(new RectangleF(x, ToolsTop + 6f, 1f, ToolHeight - 12f), c.Edge);
            x += 13f;

            var filter = scene.Filter;
            x = Choice(p, x, Texts.Profile.FilterByGrade(filter.Grade is { } grade ? TextNames.Grade(grade) : Texts.Profile.FilterUnrestricted()), filter.Grade != null, ProfileHitKind.Grade, -1, hits) + 8f;
            string speed = filter.RatePermille is int rate
                ? Texts.Common.SpeedFactor((rate / 1000.0).ToString("0.00", CultureInfo.InvariantCulture))
                : Texts.Profile.FilterUnrestricted();
            x = Choice(p, x, Texts.Profile.FilterBySpeed(speed), filter.RatePermille != null, ProfileHitKind.Speed, -1, hits) + 8f;
            string mods = filter.Mods == null ? Texts.Profile.FilterUnrestricted()
                : filter.Mods.Value.Length == 0 ? Texts.Profile.FilterWithoutMods()
                : p.Fit(filter.Mods.Value, 110f, 15f, FontFace.Text, FontWeight.SemiBold);
            x = Choice(p, x, Texts.Profile.FilterByMods(mods), filter.Mods != null, ProfileHitKind.Mods, -1, hits) + 8f;
            if (filter.Narrows || scene.View == ProfileTab.Plays && scene.Listing.Query.Length > 0)
                Choice(p, x, Texts.Profile.ResetFilters(), false, ProfileHitKind.Clear, -1, hits);
        }

        private static void DrawList(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            p.Panel(PlaysPanel);
            var listing = scene.Listing;

            var search = new RectangleF(ListArea.X + 10f, PlaysPanel.Y + 16f, 620f, 42f);
            KitControls.SearchBox(p, search, listing.Query, Texts.Profile.SearchBoxHint());
            hits.Add(new ProfileHit(ProfileHitKind.Search, -1, search));

            string only = Texts.Profile.HideRepeatPlays();
            var check = new RectangleF(search.Right + 14f, search.Y, MathF.Ceiling(p.Measure(only, 15f, FontFace.Text, FontWeight.SemiBold) + 56f), 42f);
            p.Panel(check, raised: true);
            var box = new RectangleF(check.X + 14f, check.Y + 11f, 20f, 20f);
            p.Fill(box, listing.BestOnly ? c.Accent : c.Surface, 5f);
            p.Outline(box, 5f, 2f, listing.BestOnly ? c.Accent : c.Muted);
            if (listing.BestOnly)
            {
                p.Line(new System.Numerics.Vector2(box.X + 5f, box.Y + 10f), new System.Numerics.Vector2(box.X + 9f, box.Y + 14f), 2.5f, c.OnAccent);
                p.Line(new System.Numerics.Vector2(box.X + 9f, box.Y + 14f), new System.Numerics.Vector2(box.X + 15f, box.Y + 6f), 2.5f, c.OnAccent);
            }
            p.TextMiddle(only, box.Right + 10f, check.Y + 20f, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
            hits.Add(new ProfileHit(ProfileHitKind.BestOnly, -1, check));

            var rows = scene.Insights?.Listed ?? Array.Empty<ProfilePlay>();
            p.TextMiddle(Texts.Profile.PlayCount(rows.Count),
                check.Right + 18f, check.Y + 21f, 15f, c.Muted);

            float headerTop = search.Bottom + 8f;
            foreach (var (sort, left, width) in Columns)
            {
                var r = new RectangleF(ListArea.X + left, headerTop, width, 30f);
                bool on = listing.Sort == sort;
                string label = ColumnLabel(sort);
                string text = on ? label + (listing.Ascending ? " ↑" : " ↓") : label;
                bool fromLeft = sort is ProfileSort.Grade or ProfileSort.Title;
                p.TextMiddle(text, fromLeft ? r.X + (sort == ProfileSort.Grade ? 6f : 0f) : r.Right, r.Y + 15f, 14f, on ? c.Text : c.Muted,
                    FontFace.Text, FontWeight.SemiBold, fromLeft ? TextAlign.Left : TextAlign.Right);
                hits.Add(new ProfileHit(ProfileHitKind.Sort, (int)sort, r));
            }
            p.Divider(ListArea.X, ListArea.Y - 4f, ListArea.Width);

            if (scene.Insights == null) return;
            if (rows.Count == 0)
            {
                float cx = ListArea.X + ListArea.Width / 2f, cy = ListArea.Y + ListArea.Height / 2f;
                p.TextMiddle(Texts.Common.SearchNoResults(), cx, cy - 56f, 26f, c.Text, FontFace.Display, FontWeight.Bold, TextAlign.Centre);
                p.TextMiddle(Texts.Profile.ListEmptyHint(), cx, cy - 18f, 17f, c.Muted,
                    FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                if (scene.Filter.Narrows || listing.Query.Length > 0)
                    hits.Add(new ProfileHit(ProfileHitKind.Clear, -1, CentredButton(p, Texts.Profile.ResetSearchFilters(), cx, cy + 20f)));
                return;
            }

            float scroll = Math.Clamp(scene.ListScroll, 0f, MaxListScroll(rows.Count));
            p.Renderer.PushScissor(ListArea);
            for (int i = (int)(scroll / RowPitch); i < rows.Count; i++)
            {
                float top = ListArea.Y + i * RowPitch - scroll;
                if (top >= ListArea.Bottom) break;
                DrawListRow(p, scene, rows[i], i, new RectangleF(ListArea.X, top, ListArea.Width - 12f, RowHeight), hits);
            }
            p.Renderer.PopScissor();
            Scrollbar(p, new RectangleF(ListArea.Right - 4f, ListArea.Y, 4f, ListArea.Height), scroll, rows.Count * RowPitch);
        }

        public static float MaxListScroll(int rows) => Math.Max(0f, rows * RowPitch - ListArea.Height);

        private static string PlayAccuracy(ProfilePlay play) => play.Accuracy is double accuracy ? Texts.Common.PercentValue(Number(accuracy)) : "--";

        /// <summary>When a play was made, as the list says it.</summary>
        public static string When(ProfilePlay play, ProfileInsights insights)
        {
            if (play.PlayedUtc == DateTime.MinValue) return Texts.Common.DateMissing();
            var day = ProfileInsights.DayOf(play.PlayedUtc, insights.Zone);
            int ago = insights.Today.DayNumber - day.DayNumber;
            return ago <= 0 ? Texts.Profile.DateSameDay()
                : ago == 1 ? Texts.Common.AgeOneDay()
                : ago < 14 ? Texts.Profile.DateDaysBack(ago)
                : TextNames.FullDate(day);
        }

        private static void DrawListRow(UiPainter p, ProfileScene scene, ProfilePlay play, int index, RectangleF row, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            float cy = row.Y + row.Height / 2f, radius = MathF.Min(10f, p.Skin.Shape.Radius);
            bool selected = index == scene.SelectedRow;
            var under = selected ? c.Raised : c.Surface;
            if (selected)
            {
                p.Fill(row, under, radius);
                p.Outline(row, radius, 1.5f, c.Accent);
            }

            // Clicks outside the list's area belong to whatever is drawn there.
            void Hit(ProfileHitKind kind, RectangleF r)
            {
                float top = MathF.Max(r.Y, ListArea.Y), bottom = MathF.Min(r.Bottom, ListArea.Bottom);
                if (bottom > top) hits.Add(new ProfileHit(kind, index, new RectangleF(r.X, top, r.Width, bottom - top)));
            }

            Hit(ProfileHitKind.Row, new RectangleF(row.X, row.Y, WatchLeft - 4f, row.Height));
            DrawGrade(p, play.Grade, row.X + GradeLeft, cy);
            p.Text(p.Fit(play.Title, TitleWidth, 16f, FontFace.Text, FontWeight.SemiBold), row.X + TitleLeft, row.Y + 8f, 16f, c.Text,
                FontFace.Text, FontWeight.SemiBold);
            string rules = play.Rules == null ? play.Level : play.Level.Length == 0 ? play.Rules.Value : $"{play.Level} · {play.Rules.Value}";
            if (play.IsEarlierReading)
                rules = rules.Length == 0 ? Texts.Profile.EarlierReading() : $"{rules} · {Texts.Profile.EarlierReading()}";
            p.Text(p.Fit(rules, TitleWidth, 14f), row.X + TitleLeft, row.Y + 31f, 14f, c.Muted);

            void Value(float right, string text, Colour4 colour, FontWeight weight = FontWeight.Medium) =>
                p.TextMiddle(text, row.X + right, cy, 15f, colour, FontFace.Text, weight, TextAlign.Right, tabular: true);

            Value(DifficultyRight, play.Difficulty is double d ? d.ToString("0.0", CultureInfo.InvariantCulture) : "--", c.Text);
            string rate = Texts.Common.SpeedFactor(play.Rate.ToString("0.00", CultureInfo.InvariantCulture));
            if (play.Mods.Value.Length == 0) Value(SpeedRight, rate, c.Text);
            else
            {
                p.TextMiddle(rate, row.X + SpeedRight, row.Y + 18f, 15f, c.Text, FontFace.Text, FontWeight.Medium, TextAlign.Right, tabular: true);
                p.TextMiddle(p.Fit(play.Mods.Value, 110f, 14f), row.X + SpeedRight, row.Y + 39f, 14f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);
            }
            Value(AccuracyRight, PlayAccuracy(play), c.Text, FontWeight.SemiBold);
            Value(MissesRight, play.Misses is not int misses ? "--" : misses == 0 ? Texts.Profile.MissesNone() : misses.ToString("N0", CultureInfo.InvariantCulture), c.Text);
            Value(TimingRight, play.TimingMs is double ms ? Words(ProfileMeasure.Timing, ms) : "--", c.Text);
            Value(RatingRight, play.Rating is double rating ? Number(rating) : "--", c.Text, FontWeight.Bold);
            if (scene.Insights is { } insights)
                Value(PlayedRight, When(play, insights), c.Muted);

            var watch = new RectangleF(row.X + WatchLeft, cy - ActionSize / 2f, ActionSize, ActionSize);
            var chart = new RectangleF(row.X + ChartLeft, cy - ActionSize / 2f, ActionSize, ActionSize);
            if (play.CanWatch)
            {
                p.RetryIcon(watch.X + ActionSize / 2f, cy, 20f, c.Muted);
                Hit(ProfileHitKind.RowWatch, watch);
            }
            p.PlayIcon(chart.X + ActionSize / 2f, cy, 18f, c.Muted);
            Hit(ProfileHitKind.RowChart, chart);
        }

        // What the two buttons of a row do, said beside the one under the pointer or the keyboard focus.
        private static void DrawActionTip(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            ProfileHit? named = null;
            foreach (var hit in hits)
            {
                if (hit.Kind is not (ProfileHitKind.RowWatch or ProfileHitKind.RowChart)) continue;
                bool under = scene.PlayerPointer.Position is { } at && hit.Rect.Contains(at);
                bool focused = scene.ActionFocus == hit.Kind && hit.Index == scene.SelectedRow;
                if (under || focused) named = hit;
                if (under) break;
            }
            if (named is not { } button) return;

            var c = p.Skin.Colours;
            string label = button.Kind == ProfileHitKind.RowWatch ? Texts.Profile.ReplayButtonTip() : Texts.Profile.ChartButtonTip();
            float width = p.Measure(label, 14f, FontFace.Text, FontWeight.SemiBold) + 22f;
            var tip = new RectangleF(button.Rect.Right - width, button.Rect.Y - 32f, width, 28f);
            p.Shadow(tip, 8f, 8f, 0.18f, 3f);
            p.Fill(tip, c.Text, 8f);
            p.TextMiddle(label, tip.X + 11f, tip.Y + 14f, 14f, c.Surface, FontFace.Text, FontWeight.SemiBold);
        }
    }
}
