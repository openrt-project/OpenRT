namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The Profile page (Resources/Texts/en/profile.ftl).</summary>
        public static partial class Profile
        {
            // ---------------------------------------------------------------- the player's card

            /// <summary>
            /// Where: Profile page, left card, right of the picture, under the player's name
            /// Means: the month of the first play saved on this computer, in any mode
            /// Room: about 30 letters, one line; longer text is cut
            /// </summary>
            /// <param name="month">month and year, such as March 2026</param>
            public static partial string FirstPlayDate(string month);

            /// <summary>
            /// Where: Profile page, left card, beside the signed-in badge when the local profile has a different name
            /// Means: names the local profile whose saved plays are shown on this computer
            /// Room: about 28 letters, one line; longer text is cut
            /// </summary>
            /// <param name="name">the local profile's name, such as Practice</param>
            public static partial string LocalProfileTag(string name);

            /// <summary>
            /// Where: Profile page, button beside the player's picture; a click on the picture does the same
            /// Means: opens the settings panel at the rows where the picture and the name are chosen
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string ChoosePicture();

            /// <summary>
            /// Where: Profile page, left card, small label above the large number; the chosen mode stands at the right of the same row
            /// Means: the player's one rating number for the chosen mode
            /// Room: about 28 letters, one line
            /// </summary>
            public static partial string PlayerRating();

            /// <summary>
            /// Where: Profile page, left card, under the large number, after a triangle with its tip at the top and the amount of the change
            /// Means: the rating is higher than it was that long ago; also shown when the change is zero
            /// Room: about 35 letters, one line
            /// </summary>
            /// <param name="days">the length of the span compared, always 30</param>
            public static partial string RatingRecentGain(int days);

            /// <summary>
            /// Where: the same place as profile-rating-recent-gain, after a triangle with its tip at the bottom
            /// Means: the rating is lower than it was that long ago
            /// Room: about 35 letters, one line
            /// </summary>
            /// <param name="days">the length of the span compared, always 30</param>
            public static partial string RatingRecentLoss(int days);

            /// <summary>
            /// Where: Profile page, left card, small label under a number, first of five figures
            /// Means: how many plays of the chosen mode are saved
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string TotalPlays();

            /// <summary>
            /// Where: Profile page, left card, small label under a time such as profile-duration-hours
            /// Means: the time spent in plays of the chosen mode, worked out from the length of the charts that are still installed, so it is not exact
            /// Room: about 22 letters, one line
            /// </summary>
            public static partial string TotalTime();

            /// <summary>
            /// Where: Profile page, left card, small label under a percentage
            /// Means: the mean accuracy over all plays of the chosen mode
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string AverageAccuracy();

            /// <summary>
            /// Where: Profile page, left card, small label under a percentage
            /// Means: the highest accuracy of any play of the chosen mode
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string HighestAccuracy();

            /// <summary>
            /// Where: Profile page, left card, small label under a number
            /// Means: how many plays had not a single miss
            /// Room: about 22 letters, one line
            /// </summary>
            public static partial string NoMissPlays();

            /// <summary>
            /// Where: time figure on the Profile page's card
            /// Means: a length of time under one hour
            /// Room: about 14 letters
            /// </summary>
            /// <param name="minutes">from 0 to 59</param>
            public static partial string DurationMinutes(int minutes);

            /// <summary>
            /// Where: the same figure as profile-duration-minutes
            /// Means: a length of time of an hour or more
            /// Room: about 14 letters
            /// </summary>
            /// <param name="hours">such as 3 or 1,204</param>
            /// <param name="minutes">from 0 to 59</param>
            public static partial string DurationHours(int hours, int minutes);

            // ---------------------------------------------------------------- bars by kind of pattern

            /// <summary>
            /// Where: Profile page, left card, heading over bars that rate the player for each kind of note pattern
            /// Means: the bars below are named by common-pattern-stream and the other pattern names beside it in common.ftl; they exist only for the modes with lanes
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string PatternRatings();

            /// <summary>
            /// Where: Profile page, under profile-pattern-ratings, in place of the bars
            /// Means: a mode with lanes has no bars yet; one completed chart brings them
            /// Room: about 48 letters, one line
            /// </summary>
            public static partial string PatternRatingsEmpty();

            /// <summary>
            /// Where: Profile page, under profile-pattern-ratings, in place of the bars, first of two lines
            /// Means: the chosen mode is common-typing-mode, which has no such bars; only the modes with falling notes do
            /// Room: about 48 letters, one line
            /// </summary>
            public static partial string PatternRatingsUnavailable();

            /// <summary>
            /// Where: Profile page, second line under profile-pattern-ratings-unavailable
            /// Means: which mode tabs to choose to get the bars; the three names must match the mode names on the tabs
            /// Room: about 48 letters, one line
            /// </summary>
            public static partial string PatternRatingsUnavailableHint();

            // ---------------------------------------------------------------- failed and empty page

            /// <summary>
            /// Where: Profile page, large heading in the middle of the right side
            /// Means: the saved plays and figures are not readable
            /// Room: about 75 letters, one line
            /// </summary>
            public static partial string FiguresUnreadable();

            /// <summary>
            /// Where: Profile page, line under profile-figures-unreadable
            /// Means: the problem may be temporary; the button below reloads everything
            /// Room: about 130 letters, one line
            /// </summary>
            public static partial string FiguresUnreadableHint();

            /// <summary>
            /// Where: Profile page, button under profile-figures-unreadable-hint; the key R does the same
            /// Means: reloads the page
            /// Room: about 30 letters; the button grows with its text
            /// </summary>
            public static partial string ReloadPage();

            /// <summary>
            /// Where: Profile page, large heading in the middle of the right side
            /// Means: the chosen mode has no saved play
            /// Room: about 75 letters, one line
            /// </summary>
            /// <param name="mode">the mode's name, such as 4K, 7K+1 or RhythmTyper</param>
            public static partial string ModeEmpty(string mode);

            /// <summary>
            /// Where: Profile page, line under profile-mode-empty
            /// Means: one completed chart gives the player a rating
            /// Room: about 130 letters, one line
            /// </summary>
            public static partial string ModeEmptyHint();

            /// <summary>
            /// Where: Profile page, button under profile-mode-empty-hint
            /// Means: goes to Song Select with the chosen mode's tab open
            /// Room: about 40 letters; the button grows with its text
            /// </summary>
            /// <param name="mode">the mode's name, such as 4K, 7K+1 or RhythmTyper</param>
            public static partial string ChooseChart(string mode);

            // ---------------------------------------------------------------- row of buttons over the right side

            /// <summary>
            /// Where: Profile page, first of two view buttons at the top of the right side
            /// Means: shows the page with the graphs, the calendar and the highest rated plays
            /// Room: about 12 letters; all buttons of this row share one line
            /// </summary>
            public static partial string ShowGraphs();

            /// <summary>
            /// Where: Profile page, second of the two view buttons
            /// Means: shows the table of saved plays with its search box
            /// Room: about 12 letters; all buttons of this row share one line
            /// </summary>
            public static partial string ShowPlayTable();

            /// <summary>
            /// Where: Profile page, the first two of the four time span buttons; the second is chosen when the page is first opened
            /// Means: graphs and the table of plays take only that many days back
            /// Room: about 12 letters; all buttons of this row share one line
            /// </summary>
            /// <param name="days">always 30</param>
            public static partial string ShowPastDays(int days);

            /// <summary>
            /// Where: Profile page, third of the four time span buttons
            /// Means: graphs and the table of plays take only the last year
            /// Room: about 12 letters; all buttons of this row share one line
            /// </summary>
            /// <param name="months">always 12</param>
            public static partial string ShowPastYear(int months);

            /// <summary>
            /// Where: Profile page, last of the four time span buttons
            /// Means: graphs and the table of plays take every saved play
            /// Room: about 12 letters; all buttons of this row share one line
            /// </summary>
            public static partial string ShowFullHistory();

            /// <summary>
            /// Where: Profile page, first filter button after the time spans
            /// Means: each press moves to the next letter grade, then back to no limit; only plays with that grade are counted
            /// Room: about 14 letters with the value
            /// </summary>
            /// <param name="grade">a letter grade such as SS, S or A, or the text of profile-filter-unrestricted</param>
            public static partial string FilterByGrade(string grade);

            /// <summary>
            /// Where: Profile page, second filter button
            /// Means: each press moves to the next playback speed found among the plays, then back to no limit
            /// Room: about 14 letters with the value
            /// </summary>
            /// <param name="speed">a factor such as 1.50x (see common-speed-factor), or the text of profile-filter-unrestricted</param>
            public static partial string FilterBySpeed(string speed);

            /// <summary>
            /// Where: Profile page, third filter button
            /// Means: each press moves to the next set of mods found among the plays, then back to no limit
            /// Room: about 18 letters with the value; long mod lists are cut
            /// </summary>
            /// <param name="mods">short mod codes such as DT HD, or the text of profile-filter-unrestricted or profile-filter-without-mods</param>
            public static partial string FilterByMods(string mods);

            /// <summary>
            /// Where: Profile page, value shown inside the three filter buttons
            /// Means: this filter leaves every play in
            /// Room: about 8 letters
            /// </summary>
            public static partial string FilterUnrestricted();

            /// <summary>
            /// Where: Profile page, value shown inside the mods filter button
            /// Means: only plays made with no mod at all
            /// Room: about 8 letters
            /// </summary>
            public static partial string FilterWithoutMods();

            /// <summary>
            /// Where: Profile page, button after the filter buttons, shown only while a filter or a search narrows the plays
            /// Means: removes all filters and the search text; the time span stays
            /// Room: about 12 letters; all buttons of this row share one line
            /// </summary>
            public static partial string ResetFilters();

            // ---------------------------------------------------------------- graph over time

            /// <summary>
            /// Where: Profile page, first of four small buttons at the top right of the large graph
            /// Means: the graph shows how the rating moved
            /// Room: about 12 letters; the button grows with its text
            /// </summary>
            public static partial string ShowRatingGraph();

            /// <summary>
            /// Where: Profile page, second of the four graph buttons
            /// Means: the graph shows the accuracy over time
            /// Room: about 12 letters; the button grows with its text
            /// </summary>
            public static partial string ShowAccuracyGraph();

            /// <summary>
            /// Where: Profile page, third of the four graph buttons
            /// Means: the graph shows whether notes were hit ahead of or behind their moment
            /// Room: about 12 letters; the button grows with its text
            /// </summary>
            public static partial string ShowTimingGraph();

            /// <summary>
            /// Where: Profile page, fourth of the four graph buttons
            /// Means: the graph shows how many plays were made, as bars
            /// Room: about 12 letters; the button grows with its text
            /// </summary>
            public static partial string ShowPlaysGraph();

            /// <summary>
            /// Where: Profile page, heading of the large graph
            /// Means: the player's rating as it stood at the end of each day
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string GraphRatingTitle();

            /// <summary>
            /// Where: Profile page, heading of the large graph while a grade, speed or mods filter is set
            /// Means: the graph counts the filtered plays alone, so it does not show the player's real rating
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string GraphFilteredRatingTitle();

            /// <summary>
            /// Where: Profile page, heading of the large graph
            /// Means: one point for the mean accuracy of each seven days; over very long histories one point stands for several such spans
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string GraphAccuracyTitle();

            /// <summary>
            /// Where: Profile page, heading of the large graph
            /// Means: one point for the mean hit timing of each seven days
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string GraphTimingTitle();

            /// <summary>
            /// Where: Profile page, heading of the large graph
            /// Means: one bar for the number of plays in each seven days
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string GraphPlaysTitle();

            /// <summary>
            /// Where: Profile page, small line under profile-graph-timing-title
            /// Means: how to read the graph: the unit is milliseconds; points under the zero line mean hits ahead of the note's moment, points over it mean hits behind it
            /// Room: about 100 letters, one line
            /// </summary>
            public static partial string GraphTimingLegend();

            /// <summary>
            /// Where: Profile page, beside the dashed zero line of the timing graph, in the graph's readout, and in the timing column of the table of plays
            /// Means: the mean hit timing is as good as exactly zero
            /// Room: about 11 letters, one line
            /// </summary>
            public static partial string TimingExact();

            /// <summary>
            /// Where: Profile page, timing column of the table of plays and the readout of the timing graph
            /// Means: hits came this many milliseconds ahead of the notes on average
            /// Room: about 14 letters with the number
            /// </summary>
            /// <param name="milliseconds">with one decimal, such as 4.2</param>
            public static partial string TimingBefore(string milliseconds);

            /// <summary>
            /// Where: the same places as profile-timing-before
            /// Means: hits came this many milliseconds behind the notes on average
            /// Room: about 14 letters with the number
            /// </summary>
            /// <param name="milliseconds">with one decimal, such as 4.2</param>
            public static partial string TimingAfter(string milliseconds);

            /// <summary>
            /// Where: Profile page, in the readout of the plays graph and of the calendar, and above the table of plays
            /// Means: a number of saved plays
            /// Room: about 16 letters, one line
            /// </summary>
            /// <param name="plays">such as 1 or 2,310</param>
            public static partial string PlayCount(int plays);

            /// <summary>
            /// Where: Profile page, second line of the small box read out from a point of a graph with weekly points
            /// Means: which seven days the point covers, named by their first day
            /// Room: free, the box grows with its text
            /// </summary>
            /// <param name="date">such as Mar 5, 2026</param>
            public static partial string GraphWeekTip(string date);

            /// <summary>
            /// Where: Profile page, middle of the large graph's panel, in place of the graph
            /// Means: the chosen time span has too little data for a graph; choosing a wider span helps
            /// Room: about 140 letters, one line
            /// </summary>
            public static partial string GraphDataShort();

            /// <summary>
            /// Where: the same place as profile-graph-data-short, while a filter is set
            /// Means: too few filtered plays for a graph in the chosen time span; widening the span or removing a filter helps
            /// Room: about 140 letters, one line
            /// </summary>
            public static partial string GraphFilteredDataShort();

            // ---------------------------------------------------------------- calendar

            /// <summary>
            /// Where: Profile page, heading of the small grid of squares, one square per date
            /// Means: the grid marks the dates that have plays
            /// Room: about 16 letters; a count and a colour key share the row
            /// </summary>
            public static partial string CalendarHeading();

            /// <summary>
            /// Where: Profile page, small text right of profile-calendar-heading
            /// Means: the number of days with at least one play within the span the grid covers; the first number counts days
            /// Room: about 30 letters, one line
            /// </summary>
            /// <param name="days">such as 41</param>
            /// <param name="weeks">always 28</param>
            public static partial string CalendarActiveDays(int days, int weeks);

            /// <summary>
            /// Where: Profile page, top right of the calendar, left of four coloured squares
            /// Means: the weak end of the colour scale: days with a small number of plays
            /// Room: about 8 letters
            /// </summary>
            public static partial string CalendarLegendLow();

            /// <summary>
            /// Where: Profile page, top right of the calendar, right of the four coloured squares
            /// Means: the strong end of the colour scale: days with a large number of plays
            /// Room: about 8 letters
            /// </summary>
            public static partial string CalendarLegendHigh();

            /// <summary>
            /// Where: Profile page, left of the calendar's first row
            /// Means: short name of the first day of the working week
            /// Room: 4 letters at most
            /// </summary>
            public static partial string WeekdayMonday();

            /// <summary>
            /// Where: Profile page, left of the calendar's third row
            /// Means: short name of the third day of the working week
            /// Room: 4 letters at most
            /// </summary>
            public static partial string WeekdayWednesday();

            /// <summary>
            /// Where: Profile page, left of the calendar's fifth row
            /// Means: short name of the fifth day of the working week
            /// Room: 4 letters at most
            /// </summary>
            public static partial string WeekdayFriday();

            /// <summary>
            /// Where: Profile page, first line of the small box read out from a day of the calendar
            /// Means: that date has zero saved plays
            /// Room: free, the box grows with its text
            /// </summary>
            public static partial string CalendarEmptyTip();

            // ---------------------------------------------------------------- graph of accuracy against difficulty

            /// <summary>
            /// Where: Profile page, heading of the graph made of dots
            /// Means: each dot is one play, placed by how hard the chart is and how accurate the play was
            /// Room: about 30 letters; a short note shares the row at the right
            /// </summary>
            public static partial string ScatterHeading();

            /// <summary>
            /// Where: Profile page, small note at the top right of the dot graph
            /// Means: some plays get no dot, because the game does not rate charts at the unusual speed those plays used
            /// Room: about 55 letters, one line
            /// </summary>
            /// <param name="plays">such as 1 or 12</param>
            public static partial string ScatterHiddenSpeeds(int plays);

            /// <summary>
            /// Where: the same place as profile-scatter-hidden-speeds
            /// Means: some plays get no dot, because their chart is not rated, for another reason or for mixed reasons
            /// Room: about 55 letters, one line
            /// </summary>
            /// <param name="plays">such as 1 or 12</param>
            public static partial string ScatterHiddenPlays(int plays);

            /// <summary>
            /// Where: Profile page, colour key above the dot graph, beside a filled dot
            /// Means: these plays are among the ones the player's rating is made from
            /// Room: about 35 letters, one line
            /// </summary>
            public static partial string ScatterLegendRatingPlays();

            /// <summary>
            /// Where: Profile page, colour key above the dot graph, beside a hollow ring
            /// Means: plays that the rating is not made from
            /// Room: about 35 letters, one line
            /// </summary>
            public static partial string ScatterLegendRemaining();

            /// <summary>
            /// Where: Profile page, under the numbers along the bottom of the dot graph
            /// Means: what the bottom axis measures: how hard each chart is
            /// Room: about 50 letters, one line
            /// </summary>
            public static partial string ScatterAxisLabel();

            /// <summary>
            /// Where: Profile page, middle of the dot graph's panel, in place of the dots, while no filter is set
            /// Means: the chosen time span has no play of a chart with a difficulty
            /// Room: about 80 letters, one line
            /// </summary>
            public static partial string ScatterPeriodEmpty();

            /// <summary>
            /// Where: Profile page, second line of the small box read out from a dot
            /// Means: which chart the dot is and how hard it is
            /// Room: free, the box grows; the chart name is cut before it is put in
            /// </summary>
            /// <param name="chart">song title and chart name, such as Freedom Dive [Another]</param>
            /// <param name="difficulty">with one decimal, such as 24.3</param>
            public static partial string ScatterPointTip(string chart, string difficulty);

            /// <summary>
            /// Where: Profile page, middle of the dot graph's panel and of the panel of highest rated plays
            /// Means: the filters leave no play to show
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string FilteredEmpty();

            // ---------------------------------------------------------------- highest rated plays

            /// <summary>
            /// Where: Profile page, heading of the small list at the bottom right
            /// Means: the highest rated play of each chart, at most twenty, within the time span and filters
            /// Room: about 24 letters; a button shares the row
            /// </summary>
            public static partial string HighestPlaysHeading();

            /// <summary>
            /// Where: Profile page, button at the right of profile-highest-plays-heading
            /// Means: switches to the view of profile-show-play-table
            /// Room: about 22 letters; the button grows with its text
            /// </summary>
            public static partial string OpenPlayTable();

            /// <summary>
            /// Where: Profile page, middle of the empty list of highest rated plays, while no filter is set
            /// Means: the chosen time span holds no play
            /// Room: about 65 letters, one line
            /// </summary>
            public static partial string PeriodEmpty();

            /// <summary>
            /// Where: Profile page, in place of a song title in the lists of plays and in the graph readout
            /// Means: the saved play carries no song name and its chart is not installed any more
            /// Room: about 30 letters; longer text is cut
            /// </summary>
            public static partial string ChartNameless();

            // ---------------------------------------------------------------- table of plays

            /// <summary>
            /// Where: Profile page, grey text inside the empty search box above the table
            /// Means: typing narrows the table to plays whose song title or chart name holds every typed word
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string SearchBoxHint();

            /// <summary>
            /// Where: Profile page, checkbox right of the search box, ticked at first
            /// Means: when ticked, each chart appears once, with its highest rated play
            /// Room: about 40 letters; the box grows with its text
            /// </summary>
            public static partial string HideRepeatPlays();

            /// <summary>
            /// Where: Profile page, first column name of the table; a press sorts by it and an arrow is added after the name
            /// Means: the letter grade of the play
            /// Room: 6 letters at most with the arrow
            /// </summary>
            public static partial string GradeHeading();

            /// <summary>
            /// Where: Profile page, column name of the table
            /// Means: the playback speed of the play, with its mods in small text below
            /// Room: about 9 letters with the arrow
            /// </summary>
            public static partial string SpeedHeading();

            /// <summary>
            /// Where: Profile page, column name of the table
            /// Means: how many notes were missed
            /// Room: about 10 letters with the arrow
            /// </summary>
            public static partial string MissesHeading();

            /// <summary>
            /// Where: Profile page, column name of the table
            /// Means: how far ahead of or behind the notes the hits were on average
            /// Room: about 11 letters with the arrow
            /// </summary>
            public static partial string TimingHeading();

            /// <summary>
            /// Where: Profile page, column name of the table
            /// Means: the rating number this play earned
            /// Room: about 8 letters with the arrow
            /// </summary>
            public static partial string RatingHeading();

            /// <summary>
            /// Where: Profile page, last column name of the table
            /// Means: when the play was made
            /// Room: about 10 letters with the arrow
            /// </summary>
            public static partial string DateHeading();

            /// <summary>
            /// Where: Profile page, cell of the column profile-misses-heading
            /// Means: the play had not a single miss
            /// Room: about 11 letters
            /// </summary>
            public static partial string MissesNone();

            /// <summary>
            /// Where: Profile page, line under common-search-no-results in the middle of the empty table
            /// Means: no play fits the search text, time span and filters together; changing any of them may help
            /// Room: about 130 letters, one line
            /// </summary>
            public static partial string ListEmptyHint();

            /// <summary>
            /// Where: Profile page, button under profile-list-empty-hint
            /// Means: empties the search box and removes all filters; the time span stays
            /// Room: about 40 letters; the button grows with its text
            /// </summary>
            public static partial string ResetSearchFilters();

            /// <summary>
            /// Where: Profile page, small label over the circular arrow button of a table row
            /// Means: starts the replay of that play
            /// Room: free, the label grows with its text; keep it short
            /// </summary>
            public static partial string ReplayButtonTip();

            /// <summary>
            /// Where: Profile page, small label over the triangle button of a table row
            /// Means: goes to Song Select with that chart selected; it does not start gameplay
            /// Room: free, the label grows with its text; keep it short
            /// </summary>
            public static partial string ChartButtonTip();

            /// <summary>
            /// Where: the same places as common-date-missing
            /// Means: the date is the current calendar day
            /// Room: about 14 letters
            /// </summary>
            public static partial string DateSameDay();

            /// <summary>
            /// Where: the same places as common-date-missing
            /// Means: how many calendar days lie between the date and the current day, from 2 to 13; older dates are written out
            /// Room: about 14 letters
            /// </summary>
            /// <param name="days">from 2 to 13</param>
            public static partial string DateDaysBack(int days);

            // ---------------------------------------------------------------- notices about a play

            /// <summary>
            /// Where: warning notice in a corner of the screen, under the title common-profile-screen
            /// Means: a press on a saved play led nowhere because its chart is not installed any more
            /// Room: free, wraps
            /// </summary>
            public static partial string ChartMissing();

            /// <summary>
            /// Where: warning notice in a corner of the screen, under the title common-profile-screen
            /// Means: the saved play is not readable at the moment
            /// Room: free, wraps
            /// </summary>
            public static partial string PlayUnreadable();

            // ---------------------------------------------------------------- the picture

            /// <summary>
            /// Where: the search box of the settings panel, filled in by the button profile-choose-picture
            /// Means: the words put into the search box so that the panel lists the rows for the picture and the name; they must find the settings of those names
            /// Room: about 30 letters; it is a search, not a sentence
            /// </summary>
            public static partial string PictureSearchQuery();

            /// <summary>
            /// Where: Profile page, subtitle of a play row saved from an earlier reading of its chart
            /// Means: the play was saved before a build read the chart's notes differently
            /// Room: about 18 letters, one line
            /// </summary>
            public static partial string EarlierReading();
        }
    }
}
