using System;
using System.Collections.Generic;
using System.Numerics;
using Veldrid;

namespace OpenRT.UI.Screens
{
    // The graphs: what period they look at, what they show and which point of each is read out.
    public sealed partial class ProfileScreen
    {
        private static readonly ProfilePeriod[] Periods = { ProfilePeriod.Month, ProfilePeriod.Quarter, ProfilePeriod.Year, ProfilePeriod.All };

        private ProfilePeriod period = ProfilePeriod.Quarter;
        private IReadOnlyList<ProfilePlay> history = Array.Empty<ProfilePlay>();
        private ProfileInsights? insights;
        private long insightsRequest;
        // The point of each graph the keyboard reads, or -1 before it has moved.
        private int mainCursor = -1, dotCursor = -1;
        private Vector2? pointed;

        public ProfilePeriod Period { get { lock (sync) return period; } }

        /// <summary>What the graphs show, or null while the page loads.</summary>
        public ProfileInsights? Shown { get { lock (sync) return insights; } }

        private ProfileFilter Filter => new(period);

        private ProfileInsights Insights(IReadOnlyList<ProfilePlay> plays, ProfileFilter filter) =>
            ProfileInsights.Build(plays, filter, ProfileInsights.DayOf(environment.UtcNow(), environment.Zone), environment.Zone);

        private void ForgetHistoryUnlocked()
        {
            history = Array.Empty<ProfilePlay>();
            insights = null;
            insightsRequest++;
            mainCursor = dotCursor = -1;
        }

        // A filter changed while the plays were read shows once they are worked out again.
        private void TakeHistoryUnlocked(IReadOnlyList<ProfilePlay> plays, ProfileFilter filtered, ProfileInsights built)
        {
            history = plays;
            insights = built;
            if (filtered != Filter) environment.Background(Rebuild(plays, Filter));
        }

        // The graphs shown stay until the new ones are worked out; only the newest request is taken.
        private Action Rebuild(IReadOnlyList<ProfilePlay> plays, ProfileFilter filter)
        {
            long request = ++insightsRequest;
            return () =>
            {
                var built = Insights(plays, filter);
                lock (sync)
                {
                    if (request != insightsRequest) return;
                    insights = built;
                    mainCursor = dotCursor = -1;
                }
            };
        }

        private Action? SetPeriodUnlocked(ProfilePeriod next)
        {
            if (next == period) return null;
            period = next;
            if (insights == null) return null;
            var work = Rebuild(history, Filter);
            return () => environment.Background(work);
        }

        private Action? StepPeriodUnlocked(int direction, bool wrap = false)
        {
            int at = Array.IndexOf(Periods, period) + direction;
            at = wrap ? (at + Periods.Length) % Periods.Length : Math.Clamp(at, 0, Periods.Length - 1);
            return SetPeriodUnlocked(Periods[at]);
        }

        private bool HasGraphsUnlocked() => loadState == ProfileLoadState.Success && summary is { HasPlays: true };

        // Left and Right belong to the period and to the graph that has the focus; elsewhere they switch the mode.
        private bool NavigateGraphsUnlocked(Key key)
        {
            if (key is not (Key.Left or Key.Right) || insights == null) return false;
            int direction = key == Key.Left ? -1 : 1;
            switch (focus)
            {
                case ProfileFocus.Period:
                    if (StepPeriodUnlocked(direction) is { } work) work();
                    return true;
                case ProfileFocus.MainChart:
                    int points = insights.Rating.Count;
                    if (points > 0) mainCursor = Math.Clamp((mainCursor < 0 ? points - 1 : mainCursor) + direction, 0, points - 1);
                    return true;
                case ProfileFocus.Dots:
                    int dots = insights.Dots.Count;
                    if (dots > 0) dotCursor = dotCursor < 0 ? (direction > 0 ? 0 : dots - 1) : Math.Clamp(dotCursor + direction, 0, dots - 1);
                    return true;
                default:
                    return false;
            }
        }

        // The pointer reads the point of a graph nearest to it, and the keyboard goes on from there.
        private void PointAtGraphsUnlocked(Vector2 at, DrawnFrame frame)
        {
            pointed = null;
            foreach (var hit in frame.Hits)
            {
                if (hit.Kind is not (ProfileHitKind.MainChart or ProfileHitKind.Dots) || !hit.Rect.Contains(at)) continue;
                pointed = at;
                bool main = hit.Kind == ProfileHitKind.MainChart;
                var points = main ? frame.MainPoints : frame.DotPoints;
                int nearest = -1;
                float closest = float.MaxValue;
                for (int i = 0; i < points.Count; i++)
                {
                    // The line over time is read by the day under the pointer, the dots by how near they are.
                    float away = main ? MathF.Abs(points[i].X - at.X) : Vector2.DistanceSquared(points[i], at);
                    if (away >= closest) continue;
                    closest = away;
                    nearest = i;
                }
                if (main) mainCursor = nearest;
                else dotCursor = nearest;
            }
        }

        private int MainTipUnlocked() => TipUnlocked(ProfileFocus.MainChart, ProfileHitKind.MainChart, mainCursor < 0 && insights != null ? insights.Rating.Count - 1 : mainCursor);

        private int DotTipUnlocked() => TipUnlocked(ProfileFocus.Dots, ProfileHitKind.Dots, dotCursor);

        // A point is read out while the pointer is over its graph, or while the graph has the keyboard focus.
        private int TipUnlocked(ProfileFocus stop, ProfileHitKind kind, int cursor)
        {
            if (pointed is { } at)
            {
                foreach (var hit in drawn.Hits)
                {
                    if (hit.Kind == kind && hit.Rect.Contains(at)) return cursor;
                }
            }
            return focus == stop && Visibility.Visible ? cursor : -1;
        }
    }
}
