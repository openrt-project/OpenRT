using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    // The graphs over the plays: the period they look at, the rating over time and the accuracy by difficulty.
    public sealed partial class ProfileView
    {
        public static readonly RectangleF MainPanel = new(548f, 146f, 1340f, 424f);
        public static readonly RectangleF DotsPanel = new(548f, 594f, 714f, 460f);
        public static readonly RectangleF DaysPanel = new(1286f, 594f, 602f, 204f);

        private const float ToolsTop = 88f, ToolHeight = 40f;
        private const int Ticks = 4;

        public static readonly IReadOnlyList<ProfilePeriod> Periods = new[]
        {
            ProfilePeriod.Month, ProfilePeriod.Quarter, ProfilePeriod.Year, ProfilePeriod.All
        };

        private static string PeriodLabel(ProfilePeriod period) => period switch
        {
            ProfilePeriod.Year => Texts.Profile.ShowPastYear(12),
            ProfilePeriod.All => Texts.Profile.ShowFullHistory(),
            _ => Texts.Profile.ShowPastDays((int)period)
        };

        private Vector2[] mainPoints = Array.Empty<Vector2>();
        private Vector2[] dotPoints = Array.Empty<Vector2>();

        /// <summary>Where the last drawn frame put each point of the graph over time.</summary>
        public IReadOnlyList<Vector2> MainPoints => mainPoints;

        /// <summary>Where the last drawn frame put each dot of accuracy by difficulty.</summary>
        public IReadOnlyList<Vector2> DotPoints => dotPoints;


        // One button of a row of choices; returns its right edge.
        private static float Choice(UiPainter p, float x, string label, bool on, ProfileHitKind kind, int index, List<ProfileHit> hits)
        {
            float width = MathF.Ceiling(p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 30f);
            var r = new RectangleF(x, ToolsTop, width, ToolHeight);
            p.Panel(r, raised: true, highlighted: on);
            p.TextMiddle(label, r.X + r.Width / 2f, r.Y + r.Height / 2f - (p.PanelDepth(true) > 0f ? 2f : 0f), 15f, p.PanelText(on),
                FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
            hits.Add(new ProfileHit(kind, index, r));
            return r.Right;
        }

        private static string Day(DateOnly day) => day.ToString("MMM d", CultureInfo.InvariantCulture);
        private static string FullDay(DateOnly day) => day.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
        private static string Number(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>Round values from at or under <paramref name="low"/> to at or over <paramref name="high"/>, about <paramref name="count"/> apart.</summary>
        public static double[] NiceTicks(double low, double high, int count)
        {
            double raw = (high - low) / count;
            if (!(raw > 0.0) || !double.IsFinite(raw)) raw = 1.0;
            double power = Math.Pow(10.0, Math.Floor(Math.Log10(raw)));
            double step = 10.0 * power;
            foreach (double factor in new[] { 1.0, 2.0, 5.0 })
            {
                if (factor * power >= raw)
                {
                    step = factor * power;
                    break;
                }
            }
            var ticks = new List<double>();
            double first = Math.Floor(low / step) * step, last = Math.Ceiling(high / step) * step;
            for (int i = 0; first + i * step <= last + step * 0.001; i++) ticks.Add(Math.Round(first + i * step, 6));
            if (ticks.Count < 2) ticks.Add(ticks[0] + step);
            return ticks.ToArray();
        }

        private static void GraphTitle(UiPainter p, RectangleF panel, string title) =>
            p.Text(title, panel.X + 22f, panel.Y + 18f, 18f, p.Skin.Colours.Text, FontFace.Display, FontWeight.Bold);

        private static void GraphNote(UiPainter p, RectangleF panel, string line) =>
            p.TextMiddle(line, panel.X + panel.Width / 2f, panel.Y + panel.Height / 2f, 16f, p.Skin.Colours.Muted,
                FontFace.Text, FontWeight.Regular, TextAlign.Centre);

        private static void Gridline(UiPainter p, float left, float right, float y) =>
            p.Fill(new RectangleF(left, MathF.Round(y), right - left, 1f), UiPainter.Over(p.Skin.Colours.Text.MultiplyAlpha(0.10f), p.Skin.Colours.Surface));

        private static readonly IReadOnlyList<ProfileMeasure> Measures = new[]
        {
            ProfileMeasure.Rating, ProfileMeasure.Accuracy, ProfileMeasure.Timing, ProfileMeasure.Plays
        };

        private static string MeasureLabel(ProfileMeasure measure) => measure switch
        {
            ProfileMeasure.Accuracy => Texts.Profile.ShowAccuracyGraph(),
            ProfileMeasure.Timing => Texts.Profile.ShowTimingGraph(),
            ProfileMeasure.Plays => Texts.Profile.ShowPlaysGraph(),
            _ => Texts.Profile.ShowRatingGraph()
        };

        private static string MeasureTitle(ProfileMeasure measure) => measure switch
        {
            ProfileMeasure.Accuracy => Texts.Profile.GraphAccuracyTitle(),
            ProfileMeasure.Timing => Texts.Profile.GraphTimingTitle(),
            ProfileMeasure.Plays => Texts.Profile.GraphPlaysTitle(),
            _ => Texts.Profile.GraphRatingTitle()
        };

        /// <summary>A value of the graph over time as words.</summary>
        public static string Words(ProfileMeasure measure, double value) => measure switch
        {
            ProfileMeasure.Accuracy => Texts.Common.PercentValue(Number(value)),
            ProfileMeasure.Timing => TimingWords(value),
            ProfileMeasure.Plays => Texts.Profile.PlayCount((int)value),
            _ => Number(value)
        };

        private static string TimingWords(double milliseconds)
        {
            double off = Math.Abs(milliseconds);
            if (off < 0.05) return Texts.Profile.TimingExact();
            string amount = off.ToString("0.0", CultureInfo.InvariantCulture);
            return milliseconds < 0 ? Texts.Profile.TimingBefore(amount) : Texts.Profile.TimingAfter(amount);
        }

        private static void DrawMeasures(UiPainter p, ProfileMeasure shown, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            float right = MainPanel.Right - 22f;
            for (int i = Measures.Count - 1; i >= 0; i--)
            {
                var measure = Measures[i];
                string label = MeasureLabel(measure);
                float width = MathF.Ceiling(p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 26f);
                var r = new RectangleF(right - width, MainPanel.Y + 12f, width, 32f);
                bool on = measure == shown;
                p.Fill(r, on ? c.Accent : c.Raised, 8f);
                if (!on) p.Outline(r, 8f, 1f, c.Edge);
                p.TextMiddle(label, r.X + r.Width / 2f, r.Y + r.Height / 2f, 15f, on ? c.OnAccent : c.Text,
                    FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits.Add(new ProfileHit(ProfileHitKind.Measure, (int)measure, r));
                right = r.X - 8f;
            }
        }

        private void DrawMainGraph(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = MainPanel;
            var measure = scene.Insights?.Measure ?? scene.Measure;
            p.Panel(panel);
            // A rating worked out from the filtered plays alone is not the player's rating, and is not called it.
            GraphTitle(p, panel, measure == ProfileMeasure.Rating && scene.Filter.Narrows ? Texts.Profile.GraphFilteredRatingTitle() : MeasureTitle(measure));
            if (measure == ProfileMeasure.Timing)
                p.Text(Texts.Profile.GraphTimingLegend(), panel.X + 22f, panel.Y + 44f, 14f, c.Muted);
            DrawMeasures(p, scene.Measure, hits);
            mainPoints = Array.Empty<Vector2>();

            var series = scene.Insights?.Over ?? Array.Empty<ProfilePoint>();
            bool bars = measure == ProfileMeasure.Plays;
            if (series.Count < (bars ? 1 : 2))
            {
                GraphNote(p, panel, scene.Filter.Narrows
                    ? Texts.Profile.GraphFilteredDataShort()
                    : Texts.Profile.GraphDataShort());
                return;
            }

            float left = panel.X + 76f, right = panel.Right - 92f, top = panel.Y + 74f, bottom = panel.Bottom - 46f;
            double low = double.MaxValue, high = double.MinValue;
            foreach (var point in series)
            {
                low = Math.Min(low, point.Value);
                high = Math.Max(high, point.Value);
            }
            if (bars) { low = 0.0; high = Math.Max(high, 4.0); }
            else if (measure == ProfileMeasure.Timing) { low = Math.Min(low, -1.0); high = Math.Max(high, 1.0); }
            else if (high - low < 0.5) { low -= 0.3; high += 0.3; }
            var ticks = NiceTicks(low, high, Ticks);
            double floor = ticks[0], ceiling = ticks[^1];
            float Y(double value) => (float)(bottom - (bottom - top) * (value - floor) / (ceiling - floor));

            int first = series[0].Day.DayNumber, span = Math.Max(1, series[^1].Day.DayNumber - first);
            float step = (right - left) / series.Count;
            var points = new Vector2[series.Count];
            for (int i = 0; i < points.Length; i++)
            {
                float x = bars ? left + step * (i + 0.5f) : left + (right - left) * (series[i].Day.DayNumber - first) / span;
                points[i] = new Vector2(x, Y(series[i].Value));
            }

            var line = c.AccentOn(c.Surface);
            if (measure is ProfileMeasure.Rating or ProfileMeasure.Accuracy)
            {
                var wash = UiPainter.Over(line.MultiplyAlpha(0.10f), c.Surface);
                // Upright strips on whole pixels, so that neither a seam nor a sliver shows under a long flat line.
                for (int i = 1; i < points.Length; i++)
                {
                    var a = points[i - 1];
                    var b = points[i];
                    for (float x = MathF.Round(a.X); x < MathF.Round(b.X); x += 2f)
                    {
                        float y = a.Y + (b.Y - a.Y) * Math.Clamp((x + 1f - a.X) / MathF.Max(1f, b.X - a.X), 0f, 1f);
                        p.Fill(new RectangleF(x, y, MathF.Min(2f, MathF.Round(b.X) - x), bottom - y), wash);
                    }
                }
            }
            foreach (double tick in ticks)
            {
                Gridline(p, left, right, Y(tick));
                string text = tick.ToString("0.##", CultureInfo.InvariantCulture);
                if (measure == ProfileMeasure.Accuracy) text = Texts.Common.PercentValue(text);
                else if (measure == ProfileMeasure.Timing && tick > 0) text = "+" + text;
                p.TextMiddle(text, left - 12f, Y(tick), 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            }
            for (int i = 0; i <= 4; i++)
            {
                var day = DateOnly.FromDayNumber(first + (int)Math.Round(span * i / 4.0));
                p.TextMiddle(Day(day), left + (right - left) * i / 4f, bottom + 22f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            }

            if (bars)
            {
                float width = Math.Clamp(step - 2f, 2f, 24f);
                foreach (var point in points)
                {
                    if (point.Y < bottom - 0.5f) p.Fill(new RectangleF(point.X - width / 2f, point.Y, width, bottom - point.Y), line, Math.Min(4f, width / 2f));
                }
            }
            else
            {
                if (measure == ProfileMeasure.Timing)
                {
                    for (float x = left; x < right; x += 10f)
                        p.Fill(new RectangleF(x, Y(0.0) - 1f, MathF.Min(6f, right - x), 2f), c.Muted);
                    p.TextMiddle(Texts.Profile.TimingExact(), right + 10f, Y(0.0), 14f, c.Muted);
                }
                for (int i = 1; i < points.Length; i++) p.Capsule(points[i - 1], points[i], 2.5f, line);
                var last = points[^1];
                p.Circle(last.X, last.Y, 5f, line);
                if (measure != ProfileMeasure.Timing)
                    p.TextMiddle(Words(measure, series[^1].Value), last.X + 12f, last.Y, 16f, c.Text, p.Skin.Type.NumberFace, FontWeight.Bold, tabular: true);
            }

            mainPoints = points;
            hits.Add(new ProfileHit(ProfileHitKind.MainChart, -1, new RectangleF(left - 8f, top - 8f, right - left + 16f, bottom - top + 16f)));
        }

        // ---------------------------------------------------------------- days played

        private const float CellSize = 14f, CellPitch = 18f;
        private const float GridLeft = 1350f, GridTop = 656f;
        private const int CalendarWeeks = 28;

        /// <summary>The Monday the calendar starts on when it is looked at from <paramref name="today"/>.</summary>
        public static DateOnly FirstDay(DateOnly today) => today.AddDays(-((CalendarWeeks - 1) * 7 + Weekday(today)));

        private static int Weekday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;

        private static Vector2 CellAt(DateOnly day, DateOnly today)
        {
            int at = day.DayNumber - FirstDay(today).DayNumber;
            return new Vector2(GridLeft + at / 7 * CellPitch, GridTop + at % 7 * CellPitch);
        }

        /// <summary>The day of the calendar's cell at <paramref name="at"/>, or null between or outside the cells.</summary>
        public static DateOnly? DayAt(Vector2 at, DateOnly today)
        {
            float x = at.X - GridLeft, y = at.Y - GridTop;
            if (x < 0f || y < 0f) return null;
            int week = (int)(x / CellPitch), weekday = (int)(y / CellPitch);
            if (week >= CalendarWeeks || weekday >= 7) return null;
            var day = FirstDay(today).AddDays(week * 7 + weekday);
            return day > today ? null : day;
        }

        // Four steps from the panel's colour to the accent, told apart by how strong they are.
        private static Colour4 Level(UiPainter p, int plays)
        {
            var c = p.Skin.Colours;
            if (plays <= 0) return UiPainter.Over(c.Text.MultiplyAlpha(0.09f), c.Surface);
            var full = c.AccentOn(c.Surface);
            return UiPainter.Over(full.MultiplyAlpha(0.25f * Math.Min(4, plays)), c.Surface);
        }

        private static void DrawDays(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = DaysPanel;
            p.Panel(panel);
            GraphTitle(p, panel, Texts.Profile.CalendarHeading());
            if (scene.Insights is not { } insights) return;

            var today = insights.Today;
            var first = FirstDay(today);
            int played = 0;
            for (var day = first; day <= today; day = day.AddDays(1))
            {
                insights.Days.TryGetValue(day, out int plays);
                if (plays > 0) played++;
                var at = CellAt(day, today);
                p.Fill(new RectangleF(at.X, at.Y, CellSize, CellSize), Level(p, plays), 3f);
            }
            float title = p.Measure(Texts.Profile.CalendarHeading(), 18f, FontFace.Display, FontWeight.Bold);
            p.Text(Texts.Profile.CalendarActiveDays(played, CalendarWeeks), panel.X + 34f + title, panel.Y + 21f, 14f, c.Muted);

            float x = panel.Right - 22f - p.Measure(Texts.Profile.CalendarLegendHigh(), 14f);
            p.Text(Texts.Profile.CalendarLegendHigh(), x, panel.Y + 21f, 14f, c.Muted);
            for (int level = 4; level >= 1; level--)
            {
                x -= 17f;
                p.Fill(new RectangleF(x, panel.Y + 23f, 12f, 12f), Level(p, level), 3f);
            }
            p.Text(Texts.Profile.CalendarLegendLow(), x - 8f, panel.Y + 21f, 14f, c.Muted, FontFace.Text, FontWeight.Regular, TextAlign.Right);

            foreach (var (label, row) in new[] { (Texts.Profile.WeekdayMonday(), 0), (Texts.Profile.WeekdayWednesday(), 2), (Texts.Profile.WeekdayFriday(), 4) })
                p.TextMiddle(label, panel.X + 22f, GridTop + row * CellPitch + CellSize / 2f, 14f, c.Muted);
            hits.Add(new ProfileHit(ProfileHitKind.Calendar, -1,
                new RectangleF(GridLeft, GridTop, CalendarWeeks * CellPitch, 7 * CellPitch)));
        }

        /// <summary>Why the dots are fewer than the plays.</summary>
        public static string LeftOut(int plays, bool otherSpeeds) =>
            otherSpeeds ? Texts.Profile.ScatterHiddenSpeeds(plays) : Texts.Profile.ScatterHiddenPlays(plays);

        private void DrawDots(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = DotsPanel;
            p.Panel(panel);
            GraphTitle(p, panel, Texts.Profile.ScatterHeading());
            if (scene.Insights is { WithoutDifficulty: > 0 } shown)
                p.Text(LeftOut(shown.WithoutDifficulty, shown.OnlyOtherSpeeds), panel.Right - 22f, panel.Y + 21f, 14f, c.Muted,
                    FontFace.Text, FontWeight.Regular, TextAlign.Right);
            dotPoints = Array.Empty<Vector2>();

            var dots = scene.Insights?.Dots ?? Array.Empty<ProfileDot>();
            if (dots.Count == 0)
            {
                GraphNote(p, panel, scene.Filter.Narrows ? Texts.Profile.FilteredEmpty() : Texts.Profile.ScatterPeriodEmpty());
                return;
            }

            var mark = c.AccentOn(c.Surface);
            var other = UiColourMath.ReadableOn(UiPainter.Over(c.Muted.MultiplyAlpha(0.7f), c.Surface), UiContrastCheck.LargeTextAndShapes, c.Surface);
            float legendY = panel.Y + 52f, x = panel.X + 22f;
            p.Circle(x + 5f, legendY, 5f, mark);
            x += 16f;
            x += p.TextMiddle(Texts.Profile.ScatterLegendRatingPlays(), x, legendY, 14f, c.Muted) + 20f;
            p.Ring(x + 5f, legendY, 5f, 2f, other);
            p.TextMiddle(Texts.Profile.ScatterLegendRemaining(), x + 16f, legendY, 14f, c.Muted);

            float left = panel.X + 74f, right = panel.Right - 22f, top = panel.Y + 80f, bottom = panel.Bottom - 56f;
            double easiest = double.MaxValue, hardest = double.MinValue, low = 100.0;
            foreach (var dot in dots)
            {
                easiest = Math.Min(easiest, dot.Difficulty);
                hardest = Math.Max(hardest, dot.Difficulty);
                low = Math.Min(low, dot.Accuracy);
            }
            var across = NiceTicks(easiest, hardest, 6);
            var up = NiceTicks(Math.Min(low, 99.0), 100.0, Ticks);
            double floor = up[0];
            float X(double value) => (float)(left + (right - left) * (value - across[0]) / (across[^1] - across[0]));
            float Y(double value) => (float)(bottom - (bottom - top) * (value - floor) / (100.0 - floor));

            foreach (double tick in up)
            {
                if (tick > 100.0) continue;
                Gridline(p, left, right, Y(tick));
                p.TextMiddle(Texts.Common.PercentValue(tick.ToString("0.##", CultureInfo.InvariantCulture)), left - 10f, Y(tick), 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            }
            foreach (double tick in across)
                p.TextMiddle(tick.ToString("0.##", CultureInfo.InvariantCulture), X(tick), bottom + 18f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            p.TextMiddle(Texts.Profile.ScatterAxisLabel(), (left + right) / 2f, bottom + 40f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);

            // The plays that count are filled and drawn last, so they lie on top; shape and colour both tell them apart.
            var points = new Vector2[dots.Count];
            for (int i = 0; i < dots.Count; i++)
            {
                points[i] = new Vector2(X(dots[i].Difficulty), Y(dots[i].Accuracy));
                if (!dots[i].Counts) p.Ring(points[i].X, points[i].Y, 4.5f, 1.5f, other);
            }
            for (int i = 0; i < dots.Count; i++)
            {
                if (dots[i].Counts) p.Circle(points[i].X, points[i].Y, 5f, mark);
            }
            dotPoints = points;
            hits.Add(new ProfileHit(ProfileHitKind.Dots, -1, new RectangleF(left - 8f, top - 8f, right - left + 16f, bottom - top + 16f)));
        }

        // The point read out of a graph, drawn over everything else of the page.
        private void DrawTips(UiPainter p, ProfileScene scene)
        {
            if (scene.Insights is not { } insights) return;
            if (scene.MainTip >= 0 && scene.MainTip < mainPoints.Length && scene.MainTip < insights.Over.Count)
            {
                var point = insights.Over[scene.MainTip];
                Tip(p, mainPoints[scene.MainTip], Words(insights.Measure, point.Value),
                    insights.Measure == ProfileMeasure.Rating ? FullDay(point.Day) : Texts.Profile.GraphWeekTip(FullDay(point.Day)));
            }
            if (scene.DayTip is { } day)
            {
                insights.Days.TryGetValue(day, out int plays);
                var cell = CellAt(day, insights.Today) + new Vector2(CellSize / 2f, CellSize / 2f);
                Tip(p, cell, plays == 0 ? Texts.Profile.CalendarEmptyTip() : Words(ProfileMeasure.Plays, plays), FullDay(day));
            }
            if (scene.DotTip >= 0 && scene.DotTip < dotPoints.Length && scene.DotTip < insights.Dots.Count)
            {
                var dot = insights.Dots[scene.DotTip];
                string chart = dot.Play.Level.Length > 0 ? $"{dot.Play.Title} [{dot.Play.Level}]" : dot.Play.Title;
                Tip(p, dotPoints[scene.DotTip], Texts.Common.PercentValue(Number(dot.Accuracy)),
                    Texts.Profile.ScatterPointTip(p.Fit(chart, 300f, 14f), dot.Difficulty.ToString("0.0", CultureInfo.InvariantCulture)));
            }
        }

        private static void Tip(UiPainter p, Vector2 at, string value, string detail)
        {
            var c = p.Skin.Colours;
            p.Ring(at.X, at.Y, 9f, 2f, c.Text);
            float width = MathF.Max(p.Measure(value, 17f, FontFace.Text, FontWeight.Bold), p.Measure(detail, 14f)) + 26f;
            const float height = 52f;
            float x = Math.Clamp(at.X - width / 2f, MenuRail.Width + 8f, Width - width - 8f);
            float y = at.Y - height - 16f < 70f ? at.Y + 16f : at.Y - height - 16f;
            var box = new RectangleF(x, y, width, height);
            p.Shadow(box, 9f, 8f, 0.2f, 3f);
            p.Fill(box, c.Text, 9f);
            p.TextMiddle(value, box.X + 13f, box.Y + 17f, 17f, c.Surface, FontFace.Text, FontWeight.Bold);
            p.TextMiddle(detail, box.X + 13f, box.Y + 37f, 14f, c.Surface);
        }

        private static void DrawGraphSkeletons(UiPainter p)
        {
            foreach (var panel in new[] { MainPanel, DotsPanel, DaysPanel, TopPlaysPanel })
            {
                p.Panel(panel);
                p.Skeleton(new RectangleF(panel.X + 22f, panel.Y + 20f, 220f, 22f));
                p.Skeleton(new RectangleF(panel.X + 22f, panel.Y + 66f, panel.Width - 44f, panel.Height - 88f));
            }
        }
    }
}
