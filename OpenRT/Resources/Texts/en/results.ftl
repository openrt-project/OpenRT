## Top line

# Where: results screen, top, under the song title
# Means: which chart this was and who made the song and the chart. The last part matches common-chart-author
# Room: cut off with dots when long; about 60 letters shown, one line
# $difficulty: the chart's own name, such as Insane
# $artist: the song's artist
# $mapper: who made the chart
results-chart-credits = { $difficulty }  ·  { $artist }  ·  mapped by { $mapper }

# Where: results screen, top right, when the play ended a moment ago
# Means: this play was finished moments before, less than a minute
# Room: free, one line
results-finished-now = Played just now

# Where: results screen, top right, for an older play
# Means: the play was made on the day before
# Room: free, one line
results-finished-day-before = Played yesterday

# Where: results screen, top right, for an older play
# Means: when the play was made
# Room: free, one line
# $when: common-age-minutes, common-age-hours, common-age-days, or a date such as 2026-01-31
results-finished-earlier = Played { $when }

# Where: results screen, top right, for an older play
# Means: the date of the play is not known
# Room: free, one line
results-finished-undated = Played

## Switching between sets of rules

# Where: the same switch as common-show-recorded-result
# Means: shows the numbers under the rules of the play, with their short name
# Room: about 20 letters, one line
# $rules: such as J4, R9, OD 8
results-own-rules-tab-detail = Played ({ $rules })

# Where: results screen, bottom, button that opens the ruleset preview picker while showing the play's own rules
# Means: names the rules the play was judged by; clicking opens the picker to preview other rulesets
# Room: about 44 letters with the name, cut off with dots, one line
# $ruleset: a ruleset's name, such as Official RT (OD 8) or common-show-recorded-result
results-played-ruleset-trigger = Played: { $ruleset }

# Where: results screen, bottom, accent-tinted button that opens the ruleset preview picker while previewing another ruleset
# Means: names the ruleset currently previewed; clicking opens the picker to choose another
# Room: about 44 letters with the name, cut off with dots, one line
# $ruleset: a ruleset's name, such as Rhythm Judge (R7)
results-previewing-ruleset-trigger = Previewing: { $ruleset }

# Where: results screen, heading at the top of the ruleset preview popover
# Means: lets the player recalculate the finished play under another ruleset or OD
# Room: about 24 letters, one line
results-picker-heading = Preview ruleset

# Where: results screen, ruleset preview popover, section heading for Official RT OD options
# Means: Rhythm Typer's own OD-based scoring rules
# Room: about 20 letters, one line
results-picker-official-rt-section = Official RT

# Where: results screen, ruleset preview popover, section heading for Rhythm Judge R1 to R13 options
# Means: OpenRT's own timing levels
# Room: about 20 letters, one line
results-picker-rhythm-judge-section = Rhythm Judge

# Where: results screen, ruleset preview popover, section heading for Etterna J4 to J9 options
# Means: Etterna timing levels
# Room: about 20 letters, one line
results-picker-etterna-section = Etterna

# Where: results screen, ruleset preview popover, section heading for osu!mania OD options
# Means: osu!mania OD timing rules
# Room: about 20 letters, one line
results-picker-osu-mania-section = osu!mania

# Where: results screen, ruleset preview popover, section heading for installed custom rulesets
# Means: rulesets created or added by the player
# Room: about 20 letters, one line
results-picker-custom-section = Custom

# Where: results screen, ruleset preview popover, chip for using the chart's own OD
# Means: previews the play at the chart's own overall difficulty
# Room: about 20 letters, one line
# $od: the chart's OD, such as 8.0
results-picker-chart-od = Chart OD ({ $od })

# Where: results screen, a coloured strip across the top
# Means: the numbers shown are a temporary recalculation under another ruleset; nothing is saved, and leaving the screen brings the real result back
# Room: about 150 letters, cut off with dots, one line
# $ruleset: a ruleset's name
results-temporary-view-notice = Previewing { $ruleset } — reverts on exit

# Where: button at the right end of the strip results-temporary-view-notice
# Means: goes back to the real result at once
# Room: about 12 letters, one line
results-restore-own-rules = Reset

## A play that is not saved

# Where: results screen, a coloured strip across the top. The button results-save-play-again is at the bottom of the screen
# Means: neither the score nor the replay of the play on screen could be saved, because the disk is full or the folder Replays is on a drive that is away. It can still be saved while this screen is open, and leaving the screen loses it. Replays is the folder's real name
# Room: about 200 letters, cut off with dots, one line
results-play-unsaved = This play could not be saved and will be lost if you leave this screen. Check that your disk has free space and the drive with your Replays folder is connected, then press Save again.

# Where: the same strip as results-play-unsaved
# Means: the score is saved, but the replay is not, for the same reasons. It can still be saved while this screen is open
# Room: about 200 letters, cut off with dots, one line
results-replay-unsaved = Your score is saved, but not the replay. Check that your disk has free space and the drive with your Replays folder is connected, then press Save again.

# Where: the same strip as results-play-unsaved
# Means: the replay is saved, but the score is not in the lists yet, because the game could not write its own data. Nothing is lost: it can be saved while this screen is open, and otherwise the next start of the game reads it from the replay
# Room: about 200 letters, cut off with dots, one line
results-score-unsaved = Your replay is saved, but your score is not listed yet. Check that your disk has free space, then press Save again. Otherwise, it will be added the next time you start OpenRT.

# Where: the same strip, after the button results-save-play-again was pressed
# Means: the play is being saved once more; the strip then goes away or says again what failed
# Room: about 200 letters, one line
results-play-saving = Saving this play…

# Where: the same strip, after a play on a chart whose file has a mistake
# Means: neither score nor replay of any play on this chart can be saved, because something in the chart's file is not allowed. song-select-plays-unsavable says so before the play
# Room: about 200 letters, cut off with dots, one line
results-chart-unfit = Plays on this chart can't be saved because the chart file has a problem. If a newer version is available, try that one.

# Where: results screen, bottom left row, button, shown with results-play-unsaved, results-replay-unsaved and results-score-unsaved
# Means: tries once more to save the play
# Room: about 25 letters, one line; the button grows with the text
results-save-play-again = Save again

# Where: title of a notice in the corner, after the player left a finished play before it was saved
# Means: the notice is about the play just finished; the body says what went wrong
# Room: about 45 letters, one line
results-last-play-title = Your last play

# Where: body under results-last-play-title
# Means: neither the score nor the replay of that play could be saved, and it is lost; the player can keep the next ones from being lost. Replays is the folder's real name
# Room: wraps, about 45 letters a line
results-last-play-lost = It could not be saved. Before your next play, check that your disk has free space and the drive with your Replays folder is connected.

# Where: body under results-last-play-title
# Means: the score of that play is saved, but its replay could not be. Replays is the folder's real name
# Room: wraps, about 45 letters a line
results-last-replay-lost = Your score is saved, but not the replay. Check that your disk has free space and the drive with your Replays folder is connected.

# Where: body under results-last-play-title
# Means: the replay of that play is saved, but the score could not be put into the lists. The next start of the game reads it from the replay, so nothing is lost
# Room: wraps, about 45 letters a line
results-last-score-later = Your replay is saved, but your score is not listed yet. It will be added the next time you start OpenRT. Check that your disk has free space.

## Numbers

# Where: results screen, left panel, small heading over the large points total beside the letter grade. May be shown in capitals
# Means: the points of this play
# Room: about 30 letters, one line
results-total-points = Score

# Where: results screen, small tile, first of four
# Means: the longest run of notes in a row without breaking the combo
# Room: about 40 letters, one line
results-longest-combo = Max combo

# Where: results screen, small tile, second of four, in the normal rating mode
# Means: OpenRT's own rating of how good this play was, from the chart's difficulty and the accuracy
# Room: about 40 letters, one line
results-play-rating = Rhythm Score

# Where: the same tile as results-play-rating, while the rating system of Rhythm Typer is chosen
# Means: performance points by Rhythm Typer's published formula, a unit players of such games know
# Room: about 40 letters, one line
results-rhythm-typer-points = pp

# Where: the same tile, while results-temporary-view-notice is shown and the ruleset gives no award
# Means: heading of a tile that has nothing to rate in a temporary recalculation
# Room: about 40 letters, one line
results-temporary-view-label = Preview

# Where: the same tile, while results-temporary-view-notice is shown and the play earned an award
# Means: heading over an award code such as common-award-unbroken, a mark for how clean the play was
# Room: about 40 letters, one line
results-award-label = Lamp

# Where: value of the tile headed results-temporary-view-label
# Means: the recalculated play earned none of the awards
# Room: about 16 letters, one line, large figures
results-award-none = Clear

# Where: results screen, small tile, third of four
# Means: how unevenly the presses were timed (ten times the standard deviation of the timing errors); lower is steadier
# Room: about 40 letters, one line
results-timing-spread = Unstable rate

# Where: results screen, small tile, fourth of four; its value is a signed number of milliseconds
# Means: the centre of all timing errors; below zero means the player tends to press too soon
# Room: about 40 letters, one line
results-average-error = Mean

## Timing graph

# Where: results screen, heading of the graph at the lower right. May be shown in capitals
# Means: a chart of how many presses were how far off in time
# Room: about 20 letters, one line
results-error-graph = Timing

# Where: results screen, right end of the heading line of results-error-graph
# Means: says how to read the graph. Left side is presses before the note, right side after it, and the ends are this many milliseconds away. Keep the unit ms and the two arrows
# Room: about 60 letters, one line
# $range: milliseconds, such as 180
results-error-graph-axis = early  ←  ±{ $range } ms  →  late

# Where: in place of the graph
# Means: the saved replay is still being read; the graph appears in a moment
# Room: about 60 letters, one line
results-error-graph-pending = Loading timing…

# Where: in place of the graph
# Means: the press times of this play cannot be had, because the replay is missing, damaged or cannot be judged again
# Room: about 60 letters, one line
results-error-graph-missing = Timing data unavailable

## Buttons

# Where: results screen, bottom left row, button
# Means: shows the recorded play on screen again. Offered for saved plays
# Room: about 25 letters, one line; the button grows with the text
results-view-replay = Watch replay

# Where: results screen, bottom left row, button
# Means: puts a copy of the replay file into the folder for files to share
# Room: about 25 letters, one line; the button grows with the text
results-save-replay = Export replay

## Saving a copy of a replay

# Where: title of a notice in the corner
# Means: the replay file could not be copied for sharing; the body says why
# Room: about 45 letters, wraps
results-replay-copy-failed = Export failed

# Where: title of a notice in the corner; the body is the path of the new file
# Means: the copy of the replay is now in the folder for files to share
# Room: about 45 letters, wraps
results-replay-saved = Replay exported

# Where: body of the toasts results-replay-copy-failed and results-replay-playback-failed
# Means: there is no replay file to use for this play
# Room: free, wraps
results-replay-unreachable = Replay file is unavailable.

# Where: body of the notices results-replay-copy-failed and results-replay-playback-failed
# Means: the file was there before but is gone now
# Room: free, wraps
results-replay-missing = Replay file was not found on disk.

# Where: body of the notice results-replay-copy-failed
# Means: writing the copy into the folder named Exports inside the game's data folder did not work. Exports is the folder's real name
# Room: free, wraps
results-replay-unwritten = Could not write replay to Exports.

## Showing a recorded play

# Where: title of a notice in the corner
# Means: the recorded play cannot be shown; the body says why
# Room: about 45 letters, wraps
results-replay-playback-failed = Cannot watch replay

# Where: body of the notice results-replay-playback-failed
# Means: the game does not know which chart the replay belongs to
# Room: free, wraps
results-replay-no-chart = No chart is selected for this replay.

# Where: body of the same notice
# Means: fallback when no more exact reason is known
# Room: free, wraps
results-replay-load-failed = Replay file could not be opened.

# Where: body of the same notice
# Means: the replay was made under another game's rules, which cannot be shown; OpenRT is the game's name
# Room: free, wraps
results-replay-rules-foreign = Only OpenRT ruleset replays can be watched.

# Where: body of the same notice
# Means: values inside the file are missing or make no sense
# Room: free, wraps
results-replay-values-invalid = Replay file is damaged or invalid.

# Where: body of the same notice
# Means: the replay was recorded on another chart, or on this chart before it was changed
# Room: free, wraps
results-replay-chart-mismatch = Replay belongs to a different chart.

# Where: body of the same notice
# Means: the replay uses timing rules this version of the game does not have
# Room: free, wraps
results-replay-unknown-rules = This replay uses an unsupported ruleset.

# Where: body of the same notice
# Means: reading the file went wrong
# Room: free, wraps
results-replay-read-failed = Replay file could not be read or is damaged.

# Where: body of the same notice
# Means: the folder where the game keeps replays cannot be used
# Room: free, wraps
results-replay-folder-missing = Replay storage folder is unavailable.

# Where: body of the same notice
# Means: the saved location of the replay points outside the folder named Replays, where the game keeps them, so it is refused. Replays is the folder's real name
# Room: free, wraps
results-replay-path-outside = This replay is not in your Replays folder. Move it there and restart OpenRT.

# Where: body of the same notice
# Means: the replay file is a link that leads outside the folder named Replays, so it is refused. Replays is the folder's real name
# Room: free, wraps
results-replay-link-outside = This replay is a link to a file outside your Replays folder. Replace the link with the file itself, then try again.

# Where: results screen, coloured strip across the top when viewing a play saved from an earlier reading of the chart
# Means: the play keeps its original result and was not re-judged on the current chart's notes
# Room: about 150 letters, cut off with dots, one line
results-earlier-reading-notice = Earlier reading — original result kept as played.

# Where: body of the notice results-replay-playback-failed
# Means: the replay belongs to an earlier reading whose saved notes are not available, so it cannot be watched
# Room: free, wraps
results-replay-earlier-notes-missing = The notes from this earlier reading aren't available to watch this replay.

# Where: body of the notice results-replay-playback-failed
# Means: the replay file uses an older or unknown format version that this version of OpenRT cannot open; the file stays untouched
# Room: free, wraps
results-replay-version-unsupported = This replay uses an unsupported format version and cannot be opened.
