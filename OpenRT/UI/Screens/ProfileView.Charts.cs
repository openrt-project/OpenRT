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

        private const float ToolsTop = 88f, ToolHeight = 40f;
        private const int Ticks = 4;

        public static readonly IReadOnlyList<(ProfilePeriod Period, string Label)> Periods = new[]
        {
            (ProfilePeriod.Month, "30 days"),
            (ProfilePeriod.Quarter, "90 days"),
            (ProfilePeriod.Year, "12 months"),
            (ProfilePeriod.All, "All time")
        };

        private Vector2[] mainPoints = Array.Empty<Vector2>();
        private Vector2[] dotPoints = Array.Empty<Vector2>();

        /// <summary>Where the last drawn frame put each point of the graph over time.</summary>
        public IReadOnlyList<Vector2> MainPoints => mainPoints;

        /// <summary>Where the last drawn frame put each dot of accuracy by difficulty.</summary>
        public IReadOnlyList<Vector2> DotPoints => dotPoints;

        private static void DrawTools(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            float x = BodyArea.X;
            foreach (var (period, label) in Periods)
                x = Choice(p, x, label, scene.Period == period, ProfileHitKind.Period, (int)period, hits) + 10f;
        }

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

        private void DrawMainGraph(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = MainPanel;
            p.Panel(panel);
            GraphTitle(p, panel, "Your rating after each day");
            mainPoints = Array.Empty<Vector2>();

            var series = scene.Insights?.Rating ?? Array.Empty<ProfilePoint>();
            if (series.Count < 2)
            {
                GraphNote(p, panel, "Not enough plays here to draw a line. Pick a longer time.");
                return;
            }

            float left = panel.X + 76f, right = panel.Right - 92f, top = panel.Y + 66f, bottom = panel.Bottom - 46f;
            double low = double.MaxValue, high = double.MinValue;
            foreach (var point in series)
            {
                low = Math.Min(low, point.Value);
                high = Math.Max(high, point.Value);
            }
            if (high - low < 0.5) { low -= 0.3; high += 0.3; }
            var ticks = NiceTicks(low, high, Ticks);
            double floor = ticks[0], ceiling = ticks[^1];
            int first = series[0].Day.DayNumber, span = Math.Max(1, series[^1].Day.DayNumber - first);
            Vector2 At(ProfilePoint point) => new(
                left + (right - left) * (point.Day.DayNumber - first) / span,
                (float)(bottom - (bottom - top) * (point.Value - floor) / (ceiling - floor)));

            var points = new Vector2[series.Count];
            for (int i = 0; i < points.Length; i++) points[i] = At(series[i]);

            var line = c.AccentOn(c.Surface);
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
            foreach (double tick in ticks)
            {
                float y = (float)(bottom - (bottom - top) * (tick - floor) / (ceiling - floor));
                Gridline(p, left, right, y);
                p.TextMiddle(tick.ToString("0.##", CultureInfo.InvariantCulture), left - 12f, y, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            }
            for (int i = 0; i <= 4; i++)
            {
                var day = DateOnly.FromDayNumber(first + (int)Math.Round(span * i / 4.0));
                p.TextMiddle(Day(day), left + (right - left) * i / 4f, bottom + 22f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            }
            for (int i = 1; i < points.Length; i++) p.Capsule(points[i - 1], points[i], 2.5f, line);
            var last = points[^1];
            p.Circle(last.X, last.Y, 5f, line);
            p.TextMiddle(Number(series[^1].Value), last.X + 12f, last.Y, 16f, c.Text, p.Skin.Type.NumberFace, FontWeight.Bold, tabular: true);

            mainPoints = points;
            hits.Add(new ProfileHit(ProfileHitKind.MainChart, -1, new RectangleF(left - 8f, top - 8f, right - left + 16f, bottom - top + 16f)));
        }

        private void DrawDots(UiPainter p, ProfileScene scene, List<ProfileHit> hits)
        {
            var c = p.Skin.Colours;
            var panel = DotsPanel;
            p.Panel(panel);
            GraphTitle(p, panel, "Accuracy by difficulty");
            dotPoints = Array.Empty<Vector2>();

            var dots = scene.Insights?.Dots ?? Array.Empty<ProfileDot>();
            if (dots.Count == 0)
            {
                GraphNote(p, panel, "No rated charts played in this time.");
                return;
            }

            var mark = c.AccentOn(c.Surface);
            var other = UiColourMath.ReadableOn(UiPainter.Over(c.Muted.MultiplyAlpha(0.7f), c.Surface), UiContrastCheck.LargeTextAndShapes, c.Surface);
            float legendY = panel.Y + 52f, x = panel.X + 22f;
            p.Circle(x + 5f, legendY, 5f, mark);
            x += 16f;
            x += p.TextMiddle("Counts toward your rating", x, legendY, 14f, c.Muted) + 20f;
            p.Ring(x + 5f, legendY, 5f, 2f, other);
            p.TextMiddle("Other plays", x + 16f, legendY, 14f, c.Muted);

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
                p.TextMiddle(tick.ToString("0.##", CultureInfo.InvariantCulture) + "%", left - 10f, Y(tick), 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Right);
            }
            foreach (double tick in across)
                p.TextMiddle(tick.ToString("0.##", CultureInfo.InvariantCulture), X(tick), bottom + 18f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            p.TextMiddle("Chart difficulty", (left + right) / 2f, bottom + 40f, 14f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);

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
            if (scene.MainTip >= 0 && scene.MainTip < mainPoints.Length && scene.MainTip < insights.Rating.Count)
            {
                var point = insights.Rating[scene.MainTip];
                Tip(p, mainPoints[scene.MainTip], Number(point.Value), FullDay(point.Day));
            }
            if (scene.DotTip >= 0 && scene.DotTip < dotPoints.Length && scene.DotTip < insights.Dots.Count)
            {
                var dot = insights.Dots[scene.DotTip];
                string chart = dot.Play.Level.Length > 0 ? $"{dot.Play.Title} [{dot.Play.Level}]" : dot.Play.Title;
                Tip(p, dotPoints[scene.DotTip], Number(dot.Accuracy) + "%",
                    $"{p.Fit(chart, 300f, 14f)}, difficulty {dot.Difficulty.ToString("0.0", CultureInfo.InvariantCulture)}");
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
            foreach (var panel in new[] { MainPanel, DotsPanel, TopPlaysPanel })
            {
                p.Panel(panel);
                p.Skeleton(new RectangleF(panel.X + 22f, panel.Y + 20f, 220f, 22f));
                p.Skeleton(new RectangleF(panel.X + 22f, panel.Y + 66f, panel.Width - 44f, panel.Height - 88f));
            }
        }
    }
}
