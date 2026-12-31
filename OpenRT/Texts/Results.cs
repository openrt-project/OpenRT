namespace OpenRT
{
    public static partial class Texts
    {
        /// <summary>The results screen, comparing rules, timing details and replay files (Resources/Texts/en/results.ftl).</summary>
        public static partial class Results
        {
            // ---------------------------------------------------------------- top line

            /// <summary>
            /// Where: results screen, top, under the song title
            /// Means: which chart this was and who made the song and the chart. The last part matches common-chart-author
            /// Room: cut off with dots when long; about 60 letters shown, one line
            /// </summary>
            /// <param name="difficulty">the chart's own name, such as Insane</param>
            /// <param name="artist">the song's artist</param>
            /// <param name="mapper">who made the chart</param>
            public static partial string ChartCredits(string difficulty, string artist, string mapper);

            /// <summary>
            /// Where: results screen, top right, when the play ended a moment ago
            /// Means: this play was finished moments before, less than a minute
            /// Room: free, one line
            /// </summary>
            public static partial string FinishedNow();

            /// <summary>
            /// Where: results screen, top right, for an older play
            /// Means: the play was made on the day before
            /// Room: free, one line
            /// </summary>
            public static partial string FinishedDayBefore();

            /// <summary>
            /// Where: results screen, top right, for an older play
            /// Means: when the play was made
            /// Room: free, one line
            /// </summary>
            /// <param name="when">common-age-minutes, common-age-hours, common-age-days, or a date such as 2026-01-31</param>
            public static partial string FinishedEarlier(string when);

            /// <summary>
            /// Where: results screen, top right, for an older play
            /// Means: the date of the play is not known
            /// Room: free, one line
            /// </summary>
            public static partial string FinishedUndated();

            // ---------------------------------------------------------------- switching between sets of rules

            /// <summary>
            /// Where: the same switch as common-show-recorded-result
            /// Means: shows the numbers under the rules of the play, with their short name
            /// Room: about 20 letters, one line
            /// </summary>
            /// <param name="rules">such as J4, R9, OD 8</param>
            public static partial string OwnRulesTabDetail(string rules);

            /// <summary>
            /// Where: results screen, bottom, button that opens the ruleset preview picker while showing the play's own rules
            /// Means: names the rules the play was judged by; clicking opens the picker to preview other rulesets
            /// Room: about 44 letters with the name, cut off with dots, one line
            /// </summary>
            /// <param name="ruleset">a ruleset's name, such as Official RT (OD 8) or common-show-recorded-result</param>
            public static partial string PlayedRulesetTrigger(string ruleset);

            /// <summary>
            /// Where: results screen, bottom, accent-tinted button that opens the ruleset preview picker while previewing another ruleset
            /// Means: names the ruleset currently previewed; clicking opens the picker to choose another
            /// Room: about 44 letters with the name, cut off with dots, one line
            /// </summary>
            /// <param name="ruleset">a ruleset's name, such as Rhythm Judge (R7)</param>
            public static partial string PreviewingRulesetTrigger(string ruleset);

            /// <summary>
            /// Where: results screen, heading at the top of the ruleset preview popover
            /// Means: lets the player recalculate the finished play under another ruleset or OD
            /// Room: about 24 letters, one line
            /// </summary>
            public static partial string PickerHeading();

            /// <summary>
            /// Where: results screen, ruleset preview popover, section heading for Official RT OD options
            /// Means: Rhythm Typer's own OD-based scoring rules
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string PickerOfficialRtSection();

            /// <summary>
            /// Where: results screen, ruleset preview popover, section heading for Rhythm Judge R1 to R13 options
            /// Means: OpenRT's own timing levels
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string PickerRhythmJudgeSection();

            /// <summary>
            /// Where: results screen, ruleset preview popover, section heading for Etterna J4 to J9 options
            /// Means: Etterna timing levels
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string PickerEtternaSection();

            /// <summary>
            /// Where: results screen, ruleset preview popover, section heading for osu!mania OD options
            /// Means: osu!mania OD timing rules
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string PickerOsuManiaSection();

            /// <summary>
            /// Where: results screen, ruleset preview popover, section heading for installed custom rulesets
            /// Means: rulesets created or added by the player
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string PickerCustomSection();

            /// <summary>
            /// Where: results screen, ruleset preview popover, chip for using the chart's own OD
            /// Means: previews the play at the chart's own overall difficulty
            /// Room: about 20 letters, one line
            /// </summary>
            /// <param name="od">the chart's OD, such as 8.0</param>
            public static partial string PickerChartOd(string od);

            /// <summary>
            /// Where: results screen, a coloured strip across the top
            /// Means: the numbers shown are a temporary recalculation under another ruleset; nothing is saved, and leaving the screen brings the real result back
            /// Room: about 150 letters, cut off with dots, one line
            /// </summary>
            /// <param name="ruleset">a ruleset's name</param>
            public static partial string TemporaryViewNotice(string ruleset);

            /// <summary>
            /// Where: button at the right end of the strip results-temporary-view-notice
            /// Means: goes back to the real result at once
            /// Room: about 12 letters, one line
            /// </summary>
            public static partial string RestoreOwnRules();

            // ---------------------------------------------------------------- a play that is not saved

            /// <summary>
            /// Where: results screen, a coloured strip across the top. The button results-save-play-again is at the bottom of the screen
            /// Means: neither the score nor the replay of the play on screen could be saved, because the disk is full or the folder Replays is on a drive that is away. It can still be saved while this screen is open, and leaving the screen loses it. Replays is the folder's real name
            /// Room: about 200 letters, cut off with dots, one line
            /// </summary>
            public static partial string PlayUnsaved();

            /// <summary>
            /// Where: the same strip as results-play-unsaved
            /// Means: the score is saved, but the replay is not, for the same reasons. It can still be saved while this screen is open
            /// Room: about 200 letters, cut off with dots, one line
            /// </summary>
            public static partial string ReplayUnsaved();

            /// <summary>
            /// Where: the same strip as results-play-unsaved
            /// Means: the replay is saved, but the score is not in the lists yet, because the game could not write its own data. Nothing is lost: it can be saved while this screen is open, and otherwise the next start of the game reads it from the replay
            /// Room: about 200 letters, cut off with dots, one line
            /// </summary>
            public static partial string ScoreUnsaved();

            /// <summary>
            /// Where: the same strip, after the button results-save-play-again was pressed
            /// Means: the play is being saved once more; the strip then goes away or says again what failed
            /// Room: about 200 letters, one line
            /// </summary>
            public static partial string PlaySaving();

            /// <summary>
            /// Where: the same strip, after a play on a chart whose file has a mistake
            /// Means: neither score nor replay of any play on this chart can be saved, because something in the chart's file is not allowed. song-select-plays-unsavable says so before the play
            /// Room: about 200 letters, cut off with dots, one line
            /// </summary>
            public static partial string ChartUnfit();

            /// <summary>
            /// Where: results screen, bottom left row, button, shown with results-play-unsaved, results-replay-unsaved and results-score-unsaved
            /// Means: tries once more to save the play
            /// Room: about 25 letters, one line; the button grows with the text
            /// </summary>
            public static partial string SavePlayAgain();

            /// <summary>
            /// Where: title of a notice in the corner, after the player left a finished play before it was saved
            /// Means: the notice is about the play just finished; the body says what went wrong
            /// Room: about 45 letters, one line
            /// </summary>
            public static partial string LastPlayTitle();

            /// <summary>
            /// Where: body under results-last-play-title
            /// Means: neither the score nor the replay of that play could be saved, and it is lost; the player can keep the next ones from being lost. Replays is the folder's real name
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string LastPlayLost();

            /// <summary>
            /// Where: body under results-last-play-title
            /// Means: the score of that play is saved, but its replay could not be. Replays is the folder's real name
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string LastReplayLost();

            /// <summary>
            /// Where: body under results-last-play-title
            /// Means: the replay of that play is saved, but the score could not be put into the lists. The next start of the game reads it from the replay, so nothing is lost
            /// Room: wraps, about 45 letters a line
            /// </summary>
            public static partial string LastScoreLater();

            // ---------------------------------------------------------------- numbers

            /// <summary>
            /// Where: results screen, left panel, small heading over the large points total beside the letter grade. May be shown in capitals
            /// Means: the points of this play
            /// Room: about 30 letters, one line
            /// </summary>
            public static partial string TotalPoints();

            /// <summary>
            /// Where: results screen, small tile, first of four
            /// Means: the longest run of notes in a row without breaking the combo
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string LongestCombo();

            /// <summary>
            /// Where: results screen, small tile, second of four, in the normal rating mode
            /// Means: OpenRT's own rating of how good this play was, from the chart's difficulty and the accuracy
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string PlayRating();

            /// <summary>
            /// Where: the same tile as results-play-rating, while the rating system of Rhythm Typer is chosen
            /// Means: performance points by Rhythm Typer's published formula, a unit players of such games know
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string RhythmTyperPoints();

            /// <summary>
            /// Where: the same tile, while results-temporary-view-notice is shown and the ruleset gives no award
            /// Means: heading of a tile that has nothing to rate in a temporary recalculation
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string TemporaryViewLabel();

            /// <summary>
            /// Where: the same tile, while results-temporary-view-notice is shown and the play earned an award
            /// Means: heading over an award code such as common-award-unbroken, a mark for how clean the play was
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string AwardLabel();

            /// <summary>
            /// Where: value of the tile headed results-temporary-view-label
            /// Means: the recalculated play earned none of the awards
            /// Room: about 16 letters, one line, large figures
            /// </summary>
            public static partial string AwardNone();

            /// <summary>
            /// Where: results screen, small tile, third of four
            /// Means: how unevenly the presses were timed (ten times the standard deviation of the timing errors); lower is steadier
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string TimingSpread();

            /// <summary>
            /// Where: results screen, small tile, fourth of four; its value is a signed number of milliseconds
            /// Means: the centre of all timing errors; below zero means the player tends to press too soon
            /// Room: about 40 letters, one line
            /// </summary>
            public static partial string AverageError();

            // ---------------------------------------------------------------- timing graph

            /// <summary>
            /// Where: results screen, heading of the graph at the lower right. May be shown in capitals
            /// Means: a chart of how many presses were how far off in time
            /// Room: about 20 letters, one line
            /// </summary>
            public static partial string ErrorGraph();

            /// <summary>
            /// Where: results screen, right end of the heading line of results-error-graph
            /// Means: says how to read the graph. Left side is presses before the note, right side after it, and the ends are this many milliseconds away. Keep the unit ms and the two arrows
            /// Room: about 60 letters, one line
            /// </summary>
            /// <param name="range">milliseconds, such as 180</param>
            public static partial string ErrorGraphAxis(string range);

            /// <summary>
            /// Where: in place of the graph
            /// Means: the saved replay is still being read; the graph appears in a moment
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string ErrorGraphPending();

            /// <summary>
            /// Where: in place of the graph
            /// Means: the press times of this play cannot be had, because the replay is missing, damaged or cannot be judged again
            /// Room: about 60 letters, one line
            /// </summary>
            public static partial string ErrorGraphMissing();

            // ---------------------------------------------------------------- buttons

            /// <summary>
            /// Where: results screen, bottom left row, button
            /// Means: shows the recorded play on screen again. Offered for saved plays
            /// Room: about 25 letters, one line; the button grows with the text
            /// </summary>
            public static partial string ViewReplay();

            /// <summary>
            /// Where: results screen, bottom left row, button
            /// Means: puts a copy of the replay file into the folder for files to share
            /// Room: about 25 letters, one line; the button grows with the text
            /// </summary>
            public static partial string SaveReplay();

            // ---------------------------------------------------------------- saving a copy of a replay

            /// <summary>
            /// Where: title of a notice in the corner
            /// Means: the replay file could not be copied for sharing; the body says why
            /// Room: about 45 letters, wraps
            /// </summary>
            public static partial string ReplayCopyFailed();

            /// <summary>
            /// Where: title of a notice in the corner; the body is the path of the new file
            /// Means: the copy of the replay is now in the folder for files to share
            /// Room: about 45 letters, wraps
            /// </summary>
            public static partial string ReplaySaved();

            /// <summary>
            /// Where: body of the toasts results-replay-copy-failed and results-replay-playback-failed
            /// Means: there is no replay file to use for this play
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayUnreachable();

            /// <summary>
            /// Where: body of the notices results-replay-copy-failed and results-replay-playback-failed
            /// Means: the file was there before but is gone now
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayMissing();

            /// <summary>
            /// Where: body of the notice results-replay-copy-failed
            /// Means: writing the copy into the folder named Exports inside the game's data folder did not work. Exports is the folder's real name
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayUnwritten();

            // ---------------------------------------------------------------- showing a recorded play

            /// <summary>
            /// Where: title of a notice in the corner
            /// Means: the recorded play cannot be shown; the body says why
            /// Room: about 45 letters, wraps
            /// </summary>
            public static partial string ReplayPlaybackFailed();

            /// <summary>
            /// Where: body of the notice results-replay-playback-failed
            /// Means: the game does not know which chart the replay belongs to
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayNoChart();

            /// <summary>
            /// Where: body of the same notice
            /// Means: fallback when no more exact reason is known
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayLoadFailed();

            /// <summary>
            /// Where: body of the same notice
            /// Means: the replay was made under another game's rules, which cannot be shown; OpenRT is the game's name
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayRulesForeign();

            /// <summary>
            /// Where: body of the same notice
            /// Means: values inside the file are missing or make no sense
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayValuesInvalid();

            /// <summary>
            /// Where: body of the same notice
            /// Means: the replay was recorded on another chart, or on this chart before it was changed
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayChartMismatch();

            /// <summary>
            /// Where: body of the same notice
            /// Means: the replay uses timing rules this version of the game does not have
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayUnknownRules();

            /// <summary>
            /// Where: body of the same notice
            /// Means: reading the file went wrong
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayReadFailed();

            /// <summary>
            /// Where: body of the same notice
            /// Means: the folder where the game keeps replays cannot be used
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayFolderMissing();

            /// <summary>
            /// Where: body of the same notice
            /// Means: the saved location of the replay points outside the folder named Replays, where the game keeps them, so it is refused. Replays is the folder's real name
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayPathOutside();

            /// <summary>
            /// Where: body of the same notice
            /// Means: the replay file is a link that leads outside the folder named Replays, so it is refused. Replays is the folder's real name
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayLinkOutside();

            /// <summary>
            /// Where: results screen, coloured strip across the top when viewing a play saved from an earlier reading of the chart
            /// Means: the play keeps its original result and was not re-judged on the current chart's notes
            /// Room: about 150 letters, cut off with dots, one line
            /// </summary>
            public static partial string EarlierReadingNotice();

            /// <summary>
            /// Where: body of the notice results-replay-playback-failed
            /// Means: the replay belongs to an earlier reading whose saved notes are not available, so it cannot be watched
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayEarlierNotesMissing();

            /// <summary>
            /// Where: body of the notice results-replay-playback-failed
            /// Means: the replay file uses an older or unknown format version that this version of OpenRT cannot open; the file stays untouched
            /// Room: free, wraps
            /// </summary>
            public static partial string ReplayVersionUnsupported();
        }
    }
}
