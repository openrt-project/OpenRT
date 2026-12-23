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
        private ProfileMeasure measure = ProfileMeasure.Rating;
        // The day the calendar reads out, or null before it has moved off today.
        private DateOnly? dayCursor;
        private IReadOnlyList<ProfilePlay> history = Array.Empty<ProfilePlay>();
        private ProfileInsights? insights;
        private long insightsRequest;
        // The point of each graph the keyboard reads, or -1 before it has moved.
        private int mainCursor = -1, dotCursor = -1;
        private Vector2? pointed;

        public ProfilePeriod Period { get { lock (sync) return period; } }
        public ProfileMeasure Measure { get { lock (sync) return measure; } }

        /// <summary>What the graphs show, or null while the page loads.</summary>
        public ProfileInsights? Shown { get { lock (sync) return insights; } }

        private (ProfileFilter Filter, ProfileMeasure Measure) Wanted => (new ProfileFilter(period), measure);

        private ProfileInsights Insights(IReadOnlyList<ProfilePlay> plays, (ProfileFilter Filter, ProfileMeasure Measure) wanted) =>
            ProfileInsights.Build(plays, wanted.Filter, wanted.Measure, ProfileInsights.DayOf(environment.UtcNow(), environment.Zone), environment.Zone);

        private void ForgetHistoryUnlocked()
        {
            history = Array.Empty<ProfilePlay>();
            insights = null;
            insightsRequest++;
            mainCursor = dotCursor = -1;
                    dayCursor = null;
        }

        // A filter changed while the plays were read shows once they are worked out again.
        private void TakeHistoryUnlocked(IReadOnlyList<ProfilePlay> plays, (ProfileFilter, ProfileMeasure) filtered, ProfileInsights built)
        {
            history = plays;
            insights = built;
            if (filtered != Wanted) environment.Background(Rebuild(plays, Wanted));
        }

        // The graphs shown stay until the new ones are worked out; only the newest request is taken.
        private Action Rebuild(IReadOnlyList<ProfilePlay> plays, (ProfileFilter, ProfileMeasure) wanted)
        {
            long request = ++insightsRequest;
            return () =>
            {
                var built = Insights(plays, wanted);
                lock (sync)
                {
                    if (request != insightsRequest) return;
                    insights = built;
                    mainCursor = dotCursor = -1;
                    dayCursor = null;
                }
            };
        }

        private Action? RebuildShownUnlocked()
        {
            if (insights == null) return null;
            var work = Rebuild(history, Wanted);
            return () => environment.Background(work);
        }

        private Action? SetMeasureUnlocked(ProfileMeasure next)
        {
            if (next == measure) return null;
            measure = next;
            return RebuildShownUnlocked();
        }

        private Action? StepMeasureUnlocked(int direction, bool wrap = false)
        {
            int count = Enum.GetValues<ProfileMeasure>().Length, at = (int)measure + direction;
            at = wrap ? (at + count) % count : Math.Clamp(at, 0, count - 1);
            return SetMeasureUnlocked((ProfileMeasure)at);
        }

        private Action? SetPeriodUnlocked(ProfilePeriod next)
        {
            if (next == period) return null;
            period = next;
            return RebuildShownUnlocked();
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
            if (insights == null) return false;
            if (focus == ProfileFocus.Calendar && key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                // A column of the calendar is a week.
                int days = key switch { Key.Left => -7, Key.Right => 7, Key.Up => -1, _ => 1 };
                var first = ProfileView.FirstDay(insights.Today);
                var at = (dayCursor ?? insights.Today).AddDays(days);
                dayCursor = at < first ? first : at > insights.Today ? insights.Today : at;
                return true;
            }
            if (key is not (Key.Left or Key.Right)) return false;
            int direction = key == Key.Left ? -1 : 1;
            switch (focus)
            {
                case ProfileFocus.Period:
                    if (StepPeriodUnlocked(direction) is { } work) work();
                    return true;
                case ProfileFocus.Measure:
                    if (StepMeasureUnlocked(direction) is { } step) step();
                    return true;
                case ProfileFocus.MainChart:
                    int points = insights.Over.Count;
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
                if (hit.Kind is not (ProfileHitKind.MainChart or ProfileHitKind.Dots or ProfileHitKind.Calendar) || !hit.Rect.Contains(at)) continue;
                if (hit.Kind == ProfileHitKind.Calendar)
                {
                    pointed = at;
                    if (insights != null && ProfileView.DayAt(at, insights.Today) is { } day) dayCursor = day;
                    continue;
                }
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

        private DateOnly? DayTipUnlocked() =>
            insights != null && TipUnlocked(ProfileFocus.Calendar, ProfileHitKind.Calendar, 0) == 0 ? dayCursor ?? insights.Today : null;

        private int MainTipUnlocked() => TipUnlocked(ProfileFocus.MainChart, ProfileHitKind.MainChart, mainCursor < 0 && insights != null ? insights.Over.Count - 1 : mainCursor);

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
