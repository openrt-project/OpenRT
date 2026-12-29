using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Localization;

namespace OpenRT.UI.Screens
{
    /// <summary>The two views of the plays.</summary>
    public enum ProfileTab
    {
        Overview,
        Plays
    }

    // What the player chose to see: the view, the filters, the order of the list, and the work that follows a choice.
    public sealed partial class ProfileScreen
    {
        /// <summary>Everything the graphs and the list are worked out from, apart from the plays.</summary>
        private readonly record struct ProfileRequest(ProfileFilter Filter, ProfileMeasure Measure, ProfileListing Listing);

        private static readonly ProfilePeriod[] Periods = { ProfilePeriod.Month, ProfilePeriod.Quarter, ProfilePeriod.Year, ProfilePeriod.All };

        private ProfileTab tab;
        private ProfileFilter filter = new(ProfilePeriod.Quarter);
        private ProfileMeasure measure = ProfileMeasure.Rating;
        private ProfileListing listing = ProfileListing.Default;
        private IReadOnlyList<ProfilePlay> history = Array.Empty<ProfilePlay>();
        private ProfileInsights? insights;
        // The number of the newest request for insights, and of the one shown.
        private long insightsRequest, insightsShown;
        private float listScroll;
        private int selectedRow, selectedColumn;
        private ProfileSort sortCursor = ProfileSort.Rating;
        // The play the list selects once it is worked out, or 0.
        private long seekPlay;

        public ProfileTab Tab { get { lock (sync) return tab; } }
        public ProfileFilter Filter { get { lock (sync) return filter; } }
        public ProfileMeasure Measure { get { lock (sync) return measure; } }
        public ProfileListing Listing { get { lock (sync) return listing; } }
        public int SelectedRow { get { lock (sync) return selectedRow; } }
        public float ListScroll { get { lock (sync) return listScroll; } }

        /// <summary>What the graphs and the list show, or null while the page loads.</summary>
        public ProfileInsights? Shown { get { lock (sync) return insights; } }

        private ProfileRequest Wanted => new(filter, measure, listing);

        private IReadOnlyList<ProfilePlay> Listed => insights?.Listed ?? Array.Empty<ProfilePlay>();

        private ProfileInsights Insights(IReadOnlyList<ProfilePlay> plays, ProfileRequest request) =>
            ProfileInsights.Build(plays, request.Filter, request.Measure,
                ProfileInsights.DayOf(environment.UtcNow(), environment.Zone), environment.Zone, request.Listing);

        private void ForgetHistoryUnlocked()
        {
            history = Array.Empty<ProfilePlay>();
            insights = null;
            insightsRequest++;
            ForgetCursorsUnlocked();
        }

        // A choice made while the plays were read shows once they are worked out again.
        private void TakeHistoryUnlocked(IReadOnlyList<ProfilePlay> plays, ProfileRequest asked, ProfileInsights built)
        {
            history = plays;
            ShowUnlocked(built);
            if (asked != Wanted) environment.Background(Rebuild(plays, Wanted));
        }

        // What is shown stays until the new is worked out; only the newest request is taken.
        private Action Rebuild(IReadOnlyList<ProfilePlay> plays, ProfileRequest asked)
        {
            long request = ++insightsRequest;
            return () =>
            {
                var built = Insights(plays, asked);
                lock (sync)
                {
                    if (request == insightsRequest) ShowUnlocked(built);
                }
            };
        }

        private void ShowUnlocked(ProfileInsights built)
        {
            insights = built;
            insightsShown = insightsRequest;
            ForgetCursorsUnlocked();
            int count = built.Listed.Count;
            selectedRow = Math.Clamp(selectedRow, 0, Math.Max(0, count - 1));
            KeepColumnUnlocked();
            listScroll = Math.Clamp(listScroll, 0f, ProfileView.MaxListScroll(count));
            selectedPlay = Math.Clamp(selectedPlay, 0, Math.Max(0, built.Top.Count - 1));
            scroll = Math.Clamp(scroll, 0f, ProfileView.MaxTopScroll(built.Top.Count));
            // The focus does not rest on a control that is not shown, such as Retry once the page has loaded.
            if (loadState == ProfileLoadState.Success && !OffersUnlocked(focus)) focus = ProfileFocus.Modes;
            if (seekPlay == 0) return;
            for (int i = 0; i < count; i++)
            {
                if (built.Listed[i].Id != seekPlay) continue;
                seekPlay = 0;
                SelectRowUnlocked(i);
                return;
            }
        }

        // Shows what was read again without moving the player: the selected play stays selected wherever the new numbers put
        // it, and the filters, the scroll positions and the points read out on the graphs stay.
        private void TakeRefreshUnlocked(ProfileModeSummary fresh, IReadOnlyList<ProfilePlay> plays, ProfileInsights built)
        {
            // While a choice is still being worked out, the rows shown are not the ones it starts at the top of.
            var row = insightsShown == insightsRequest && selectedRow < Listed.Count ? Listed[selectedRow] : null;
            var best = insights != null && selectedPlay < insights.Top.Count ? insights.Top[selectedPlay] : null;
            var dot = insights != null && dotCursor >= 0 && dotCursor < insights.Dots.Count ? insights.Dots[dotCursor].Play : null;
            int point = mainCursor;
            var day = dayCursor;

            summary = fresh;
            history = plays;
            // Drops a rebuild from the plays read before.
            insightsRequest++;
            ShowUnlocked(built);

            if (row != null && IndexOf(built.Listed, row) is int at)
            {
                selectedRow = at;
                KeepColumnUnlocked();
            }
            if (best != null && IndexOf(built.Top, best) is int rank) selectedPlay = rank;
            mainCursor = Math.Min(point, built.Over.Count - 1);
            if (dot != null && IndexOf(built.Dots.Select(d => d.Play).ToList(), dot) is int under) dotCursor = under;
            dayCursor = day;
        }

        // The play itself, or else the one of its chart, where a better play has taken its place.
        private static int? IndexOf(IReadOnlyList<ProfilePlay> plays, ProfilePlay play)
        {
            int? sameChart = null;
            for (int i = 0; i < plays.Count; i++)
            {
                if (plays[i].Id == play.Id) return i;
                if (sameChart == null && plays[i].ChartKey == play.ChartKey) sameChart = i;
            }
            return sameChart;
        }

        // Makes the change to what is wanted and returns the work it asks for, to run outside the lock.
        private Action? RebuildShownUnlocked()
        {
            if (insights == null) return null;
            var work = Rebuild(history, Wanted);
            return () => environment.Background(work);
        }

        private void ShowTabUnlocked(ProfileTab next)
        {
            tab = next;
            if (!OffersUnlocked(focus)) focus = ProfileFocus.View;
        }

        private Action? SetFilterUnlocked(ProfileFilter next)
        {
            if (next == filter) return null;
            filter = next;
            selectedRow = 0;
            listScroll = 0f;
            return RebuildShownUnlocked();
        }

        private Action? SetMeasureUnlocked(ProfileMeasure next)
        {
            if (next == measure) return null;
            measure = next;
            return RebuildShownUnlocked();
        }

        private Action? SetListingUnlocked(ProfileListing next)
        {
            if (next == listing) return null;
            listing = next;
            selectedRow = 0;
            listScroll = 0f;
            return RebuildShownUnlocked();
        }

        private Action? StepPeriodUnlocked(int direction, bool wrap)
        {
            int at = Step(Periods.Length, Array.IndexOf(Periods, filter.Period), direction, wrap);
            return SetFilterUnlocked(filter with { Period = Periods[at] });
        }

        private Action? StepMeasureUnlocked(int direction, bool wrap) =>
            SetMeasureUnlocked((ProfileMeasure)Step(Enum.GetValues<ProfileMeasure>().Length, (int)measure, direction, wrap));

        private static int Step(int count, int at, int direction, bool wrap) =>
            wrap ? ((at + direction) % count + count) % count : Math.Clamp(at + direction, 0, count - 1);

        // A filter goes through "any" and then each value the mode's plays have.
        private Action? StepFilterUnlocked(ProfileFocus which, int direction)
        {
            if (insights is not { } shown) return null;
            return which switch
            {
                ProfileFocus.Grade => SetFilterUnlocked(filter with { Grade = Choose(shown.Grades, shown.Grades.ToList().IndexOf(filter.Grade!), direction) }),
                ProfileFocus.Mods => SetFilterUnlocked(filter with { Mods = Choose(shown.ModSets, IndexOfMods(shown.ModSets, filter.Mods), direction) }),
                _ => SetFilterUnlocked(filter with { RatePermille = NextRate(shown.Rates, filter.RatePermille, direction) })
            };
        }

        // The value after the one at "at", where -1 and no value at all stand for any.
        private static T? Choose<T>(IReadOnlyList<T> values, int at, int direction) where T : class
        {
            int next = Step(values.Count + 1, at + 1, direction, wrap: true);
            return next == 0 ? null : values[next - 1];
        }

        // By the chips' words: plays read again are new objects, and words made at the same time compare alike.
        private static int IndexOfMods(IReadOnlyList<TextBuilt<string>> sets, TextBuilt<string>? chosen)
        {
            for (int i = 0; chosen != null && i < sets.Count; i++)
            {
                if (sets[i].Value == chosen.Value) return i;
            }
            return -1;
        }

        private static int? NextRate(IReadOnlyList<int> rates, int? current, int direction)
        {
            int at = current is int rate ? rates.ToList().IndexOf(rate) : -1;
            int next = Step(rates.Count + 1, at + 1, direction, wrap: true);
            return next == 0 ? null : rates[next - 1];
        }

        private Action? ClearUnlocked()
        {
            var work = SetFilterUnlocked(new ProfileFilter(filter.Period));
            var search = SetListingUnlocked(listing with { Query = "" });
            if (!OffersUnlocked(focus)) focus = ProfileFocus.View;
            // The second rebuild covers the first: only the newest is taken.
            return search ?? work;
        }

        // A second choice of the column turns the order round; a new column starts the way it is mostly read.
        private Action? SortUnlocked(ProfileSort by)
        {
            sortCursor = by;
            bool ascending = listing.Sort == by ? !listing.Ascending : by is ProfileSort.Title or ProfileSort.Misses or ProfileSort.Timing;
            return SetListingUnlocked(listing with { Sort = by, Ascending = ascending });
        }

        private void SelectRowUnlocked(int row)
        {
            if (Listed.Count == 0) return;
            selectedRow = Math.Clamp(row, 0, Listed.Count - 1);
            KeepColumnUnlocked();
            float top = selectedRow * ProfileView.RowPitch, height = ProfileView.ListArea.Height;
            if (top < listScroll) listScroll = top;
            else if (top + ProfileView.RowPitch > listScroll + height) listScroll = top + ProfileView.RowPitch - height;
        }

        // The focus goes back to the row's first button where the row chosen does not have the one it was on.
        private void KeepColumnUnlocked()
        {
            if (selectedColumn == 1 && selectedRow < Listed.Count && !Listed[selectedRow].CanWatch) selectedColumn = 0;
        }

        // Opens the list on one play of the graphs: every play of the filters is listed, so that it is there.
        private Action? ShowPlayUnlocked(ProfilePlay play)
        {
            seekPlay = play.Id;
            ShowTabUnlocked(ProfileTab.Plays);
            focus = ProfileFocus.List;
            selectedColumn = 0;
            var work = SetListingUnlocked(listing with { BestOnly = false, Query = "" });
            if (work != null) return work;
            if (insights != null) ShowUnlocked(insights);
            return null;
        }

        private Action? OpenRowUnlocked(int row, int column)
        {
            if (row < 0 || row >= Listed.Count) return null;
            var play = Listed[row];
            selectedRow = row;
            selectedColumn = column;
            var keymode = ActiveKeymodeUnlocked();
            return column == 2
                ? () => environment.PlayChart(play.ChartHash, play.ChartName, keymode)
                : () => environment.OpenPlay(play.ReplayPath, play.ChartHash, play.ChartName, column == 1);
        }

        private Action? OpenTopPlayUnlocked(int index)
        {
            if (insights == null || index < 0 || index >= insights.Top.Count) return null;
            selectedPlay = index;
            var play = insights.Top[index];
            return () => environment.OpenPlay(play.ReplayPath, play.ChartHash, play.ChartName, false);
        }

        /// <summary>
        /// Opens the page again as it was left, after a play's results opened from it: the same mode, view, filters and
        /// place in the list.
        /// </summary>
        public void Reopen()
        {
            var keymode = ActiveKeymode;
            if (!IsOpen) Open(keymode, asLeft: true);
        }

        // A page opened anew starts on the overview with nothing filtered; the period, the measure and the order are kept.
        private void ArriveUnlocked(bool asLeft)
        {
            if (asLeft)
            {
                seekPlay = tab == ProfileTab.Plays && selectedRow < Listed.Count ? Listed[selectedRow].Id : 0;
                focus = tab == ProfileTab.Plays ? ProfileFocus.List : ProfileFocus.Modes;
                return;
            }
            tab = ProfileTab.Overview;
            filter = new ProfileFilter(filter.Period);
            listing = listing with { Query = "" };
            ForgetPlaceUnlocked();
            focus = ProfileFocus.Modes;
        }

        private void ForgetPlaceUnlocked()
        {
            listScroll = 0f;
            selectedRow = selectedColumn = 0;
            seekPlay = 0;
        }
    }
}
