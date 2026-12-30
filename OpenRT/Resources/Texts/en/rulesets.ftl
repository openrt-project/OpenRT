## The rulesets screen: top bar and filters

# Where: rulesets screen, name of the screen in the top bar
# Means: the screen that lists the sets of scoring rules
# Room: about 16 letters, one line
rulesets-screen-title = Rulesets

# Where: rulesets screen, top bar, after the screen's name
# Means: how many rulesets the current filter shows
# Room: about 20 letters, one line
# $count: a number such as 12
rulesets-list-count = { $count ->
    [one] { $count } available
   *[other] { $count } available
}

# Where: rulesets screen, button in the top bar
# Means: asks for a ruleset file and adds it; .ruleset is the file ending and stays as written
# Room: about 20 letters, one line
rulesets-add-file = Import .ruleset

# Where: rulesets screen, button in the top bar, button in the details card, and hint beside the C key
# Means: opens the screen that puts two rulesets side by side
# Room: about 16 letters, one line
rulesets-compare-rulesets = Compare

# Where: rulesets screen, first filter tab in the list at the left, also the heading of the list while it is chosen
# Means: the list shows every ruleset
# Room: about 24 letters, one line
rulesets-filter-everything = All

# Where: rulesets screen, filter tab with a star, also the heading of the list
# Means: only rulesets the player marked with the star
# Room: about 20 letters, the star is drawn after it
rulesets-filter-starred = Pinned

# Where: rulesets screen, filter tab, heading of the list, and a small chip on each row
# Means: rulesets that come with the game
# Room: about 14 letters on the chip
rulesets-source-shipped = Built-in

# Where: rulesets screen, filter tab, heading of the list, chip on each row, and a value in the details card
# Means: rulesets the player made or added
# Room: about 14 letters on the chip
rulesets-source-own = Custom

## The list of rulesets

# Where: rulesets screen, line under the heading of the list
# Means: the rulesets shipped with the game cannot be altered; a player makes a copy to alter one
# Room: about 90 letters, one line
rulesets-list-explanation = Built-in presets are read-only; clone one to customize it.

# Where: rulesets screen, grey text in the empty search box above the list
# Means: typing narrows the list by the ruleset's name or its short badge
# Room: about 75 letters, one line
rulesets-search-box-hint = Filter by name or abbreviation…

# Where: rulesets screen, card with a progress bar above the list while a file is being read
# Means: a ruleset file is being added right now
# Room: about 60 letters, one line
rulesets-file-reading = Importing ruleset…

# Where: rulesets screen, middle of the empty list
# Means: the filter and search together leave nothing to show
# Room: about 75 letters, one line
rulesets-list-empty = No rulesets match this filter.

# Where: rulesets screen, smaller line under rulesets-list-empty
# Means: two ways to get something into the list: add a file, or show rulesets-filter-everything; .ruleset is the file ending
# Room: about 90 letters, one line
rulesets-list-empty-advice = Import a .ruleset file or switch to All rulesets.

# Where: rulesets screen, green chip on the row of the ruleset in use, and the label of the details button that would choose it when it is already in use
# Means: new plays are judged by this ruleset
# Room: about 10 letters on the chip
rulesets-ruleset-in-use = Active

## Ranges of time around a note

# Where: second line of a ruleset row, the card headed rulesets-timing-windows in the editor, and the comparison table
# Means: the ruleset has no time range for a hit at all
# Room: about 40 letters
rulesets-windows-missing = No hit windows

# Where: the same places as rulesets-windows-missing
# Means: a window equally wide before and after the note
# Room: about 12 letters
# $ms: a number such as 22.5
rulesets-window-symmetric = ±{ $ms } ms

# Where: the same places as rulesets-windows-missing
# Means: a window with different widths before and after the note
# Room: about 16 letters
# $early: milliseconds before, such as 40
# $late: milliseconds after, such as 60
rulesets-window-uneven = -{ $early }/+{ $late } ms

# Where: the same places as rulesets-windows-missing
# Means: the range from the strictest window to the widest one
# Room: about 34 letters
# $tightest: a rulesets-window-symmetric or rulesets-window-uneven text
# $widest: the same kind of text
rulesets-window-span = { $tightest } to { $widest }

## Summaries of accuracy, long notes and mines

# Where: row of the list, details card, editor card and comparison table
# Means: accuracy follows a smooth curve over the timing error, at the named strictness
# Room: about 40 letters
# $level: a level code such as J4 or R7
rulesets-accuracy-curve-summary = Continuous curve ({ $level })

# Where: the same places as rulesets-accuracy-curve-summary
# Means: an accuracy method the game does not recognise; should never show
# Room: about 40 letters
rulesets-accuracy-unrecognised = Custom accuracy

# Where: details card and comparison table, row of rulesets-holds-label
# Means: a long note only has to stay held; releasing within the named time before its end is forgiven
# Room: about 42 letters
# $ms: a number such as 100
rulesets-holds-stay-summary = Keep held ({ $ms } ms grace)

# Where: the same places as rulesets-holds-stay-summary
# Means: letting a long note go too early costs a penalty; the named time is forgiven
# Room: about 42 letters
# $ms: a number such as 100
rulesets-holds-early-penalty-summary = Drop penalty ({ $ms } ms grace)

# Where: details card and comparison table, row of rulesets-mines-label
# Means: mine notes count, with the named timing range around each
# Room: about 42 letters
# $ms: a number such as 90
rulesets-mines-on-summary = On ({ $ms } ms)

## The right card of the rulesets screen

# Where: heading of the right card while nothing is selected, and the first heading inside the editor's first section
# Means: the basic facts about one ruleset
# Room: about 34 letters, one line
rulesets-details-heading = Details

# Where: rulesets screen, line under rulesets-details-heading
# Means: nothing is selected, so there is nothing to show; choosing a row lets the player look at it or change it
# Room: about 65 letters, one line
rulesets-details-empty = Select a ruleset to inspect or customize it.

# Where: rulesets screen, details card, line under the name of a Rhythm Judge ruleset
# Means: this timing system was made for the game; its rules are fixed and no copy of it can be made
# Room: about 65 letters, one line, longer text is cut
rulesets-rhythm-judge-explanation = OpenRT's own timing levels. Cannot be edited or cloned.

# Where: rulesets screen, details card, line under the name of a shipped ruleset that has no description
# Means: a copy of it can be changed: how close hits must be, what each grade is worth, and the clear awards
# Room: about 65 letters, one line, longer text is cut
rulesets-shipped-explanation = Built-in preset. Clone it to edit timing windows, weights, and lamps.

# Where: rulesets screen, details card, line under the name of a player's ruleset that has no description
# Means: the ruleset is a file in the game's folder for rulesets
# Room: about 65 letters, one line
rulesets-own-explanation = Custom ruleset saved in your Rulesets folder.

# Where: label above the timing bar in the details card, heading of the left card of the comparison screen, editor section in the list at the left and editor card
# Means: how close to the note a hit has to be for each grade
# Room: about 28 letters, one line
rulesets-timing-windows = Timing windows

# Where: rulesets screen, details card and comparison table, name of a fact
# Means: which mode of play the ruleset is for
# Room: about 17 letters
rulesets-mode-label = Mode

# Where: rulesets screen, details card, name of a fact
# Means: whether the ruleset came with the game or from the player
# Room: about 17 letters
rulesets-source-label = Origin

# Where: rulesets screen, details card, value of rulesets-source-label
# Means: it came with the game and cannot be changed
# Room: about 55 letters
rulesets-source-locked = Built-in (read-only)

# Where: details card fact, comparison table row, and a heading in the editor
# Means: the rules for long notes that are held down
# Room: about 17 letters
rulesets-holds-label = Hold notes

# Where: details card fact, comparison table row, and a heading in the editor
# Means: the notes that must not be hit
# Room: about 17 letters
rulesets-mines-label = Mines

# Where: rulesets screen, details card, value of the judgments fact
# Means: how many timing grades, letter grades and clear awards the ruleset has
# Room: about 55 letters, one line
# $tiers: a number such as 6
# $grades: a number such as 7
# $lamps: a number such as 5
rulesets-counts-full = { $tiers ->
        [one] { $tiers } tiers
       *[other] { $tiers } tiers
    } · { $grades ->
        [one] { $grades } grades
       *[other] { $grades } grades
    } · { $lamps ->
        [one] { $lamps } lamps
       *[other] { $lamps } lamps
    }

# Where: editor, first section, small card for the timing grades
# Means: how many timing grades there are
# Room: about 40 letters
# $tiers: a number such as 6
rulesets-counts-tiers = { $tiers ->
    [one] { $tiers } tiers
   *[other] { $tiers } tiers
}

# Where: editor, first section, small card for letter grades and clear awards
# Means: how many of each there are
# Room: about 40 letters
# $grades: a number such as 7
# $lamps: a number such as 5
rulesets-counts-rewards = { $grades ->
        [one] { $grades } grades
       *[other] { $grades } grades
    } · { $lamps ->
        [one] { $lamps } lamps
       *[other] { $lamps } lamps
    }

## Buttons of the details card

# Where: rulesets screen, upper left button of the details card, and hint beside Enter
# Means: makes the selected ruleset the one that judges new plays
# Room: about 26 letters
rulesets-use-ruleset = Set active

# Where: rulesets screen, button of the details card for a shipped ruleset
# Means: makes a copy and opens the editor on it, because the original cannot be changed
# Room: about 26 letters
rulesets-copy-to-edit = Clone to edit

# Where: rulesets screen, button of the details card for a player's own ruleset
# Means: opens the editor on this ruleset
# Room: about 26 letters
rulesets-edit-ruleset = Edit ruleset

# Where: rulesets screen, lower left button of the details card
# Means: makes a second, editable ruleset with the same rules, without opening it
# Room: about 16 letters
rulesets-copy-ruleset = Clone

# Where: rulesets screen, lower right button of the details card (greyed for shipped rulesets) and the red button of the confirm dialog
# Means: erases the player's ruleset file
# Room: about 16 letters
rulesets-remove-ruleset = Delete

## Key hints of the rulesets screen

# Where: rulesets screen, key hint strip, beside Ctrl+Tab
# Means: goes to the next filter tab
# Room: about 16 letters
rulesets-change-filter = Filter mode

# Where: rulesets screen, key hint strip beside the up and down arrows; also the text of an empty picker on the comparison screen
# Means: choose one ruleset from the list
# Room: about 20 letters
rulesets-choose-ruleset = Select ruleset

# Where: rulesets screen, key hint strip, beside the E key
# Means: opens the editor, making a copy first when the ruleset came with the game
# Room: about 18 letters
rulesets-edit-or-copy = Edit or clone

## Messages on the rulesets screen

# Where: rulesets screen, card above the list, after a ruleset was chosen
# Means: the chosen ruleset now judges new plays of that mode
# Room: about 58 letters, one line, longer text is cut
# $name: a ruleset's name
# $mode: common-lane-mode, common-typing-mode or rulesets-mode-target-any
rulesets-ruleset-activated = { $name } is now active for { $mode }.

# Where: rulesets screen, card above the list
# Means: a copy was made; this is the copy's name
# Room: about 58 letters, one line
# $name: a ruleset's name
rulesets-ruleset-copied = Cloned to "{ $name }".

# Where: rulesets screen, card above the list, failure
# Means: the copy could not be written
# Room: about 58 letters, one line
rulesets-copy-failed = Could not clone that ruleset.

# Where: rulesets screen, card above the list, when the copy or edit key is pressed on a Rhythm Judge ruleset
# Means: Rhythm Judge can be neither changed nor copied
# Room: about 58 letters, one line
rulesets-rhythm-judge-locked = Rhythm Judge cannot be edited or cloned.

# Where: rulesets screen, card above the list, when the Delete key is pressed on a shipped ruleset
# Means: rulesets that come with the game stay
# Room: about 58 letters, one line
rulesets-shipped-protected = Built-in rulesets cannot be deleted.

# Where: rulesets screen, card above the list
# Means: the file was gone before the game tried to erase it
# Room: about 58 letters, one line
rulesets-ruleset-already-gone = That custom ruleset was already removed.

# Where: rulesets screen, card above the list
# Means: the ruleset is gone now
# Room: about 58 letters, one line
# $name: a ruleset's name
rulesets-ruleset-removed = Deleted "{ $name }".

# Where: rulesets screen, card above the list, failure
# Means: the file could not be erased
# Room: about 58 letters, one line
rulesets-remove-failed = Could not delete that ruleset file.

# Where: rulesets screen, card above the list, failure
# Means: the star of a ruleset (rulesets-filter-starred) could not be set or taken away: mostly a full disk or one that takes no changes
# Room: about 58 letters, one line
rulesets-star-failed = Could not update pins. The drive may be full or read-only.

# Where: rulesets screen, card above the list, failure
# Means: no file window exists on this system; the player can still drag a file with the ending .ruleset into the game, or put it in the folder that common-open-folder opens
# Room: about 58 letters, one line, longer text is cut today
rulesets-file-window-missing = File picker is unavailable here. Drop a .ruleset file onto the window or open the Rulesets folder.

# Where: rulesets screen, card above the list
# Means: the file was added under this name
# Room: about 58 letters, one line
# $name: a ruleset's name
rulesets-ruleset-added = Imported "{ $name }".

# Where: rulesets screen, card above the list
# Means: the system was asked to show the folder for rulesets
# Room: about 58 letters, one line
rulesets-folder-opened = Opened the Rulesets folder.

# Where: rulesets screen, card above the list, failure
# Means: the folder for rulesets could not be created or shown
# Room: about 58 letters, one line
rulesets-folder-failed = Could not open the Rulesets folder.

# Where: rulesets screen, card above the list, failure after adding a file
# Means: the chosen file does not exist
# Room: about 58 letters, one line
rulesets-file-missing = That ruleset file could not be found.

# Where: the same card as rulesets-file-missing
# Means: the file holds nothing or is over the limit of 1 MB
# Room: about 58 letters, one line
rulesets-file-size-invalid = That ruleset file is empty or too large (max 1 MB).

# Where: the same card as rulesets-file-missing
# Means: the chosen file only points to another file, which is refused
# Room: about 58 letters, one line
rulesets-file-link-refused = Shortcut or link files cannot be imported as rulesets.

# Where: the same card as rulesets-file-missing
# Means: the location of the file is not accepted
# Room: about 58 letters, one line
rulesets-file-path-refused = That file path cannot be imported.

# Where: the same card as rulesets-file-missing
# Means: the file is damaged or not in the JSON data format; .ruleset is the file ending
# Room: about 58 letters, one line, longer text is cut today
rulesets-file-unreadable = Could not read that .ruleset file. Make sure it is valid JSON.

# Where: the same card as rulesets-file-missing
# Means: the file was read, but its rules break a limit, so nothing was added
# Room: about 58 letters, one line, longer text is cut today
rulesets-file-values-invalid = That ruleset has invalid timing windows or settings and could not be imported.

# Where: the same card as rulesets-file-missing
# Means: adding the file failed for any other reason
# Room: about 58 letters, one line
rulesets-file-add-failed = Could not import that ruleset file.

## Question before a ruleset is erased

# Where: rulesets screen, title of the dialog
# Means: asks whether the player's ruleset should be erased
# Room: about 50 letters, one line
rulesets-confirm-remove = Delete custom ruleset?

# Where: first line of the dialog under rulesets-confirm-remove
# Means: names the ruleset whose file leaves the rulesets folder
# Room: about 75 letters, one line, longer text is cut
# $name: a ruleset's name
rulesets-confirm-remove-detail = Remove "{ $name }" from your Rulesets folder?

# Where: second line of the same dialog
# Means: saved scores stay, and rulesets that come with the game are not touched
# Room: about 75 letters, one line, longer text is cut
rulesets-confirm-remove-effect = Existing scores remain in your history, and built-in presets are never affected.

## Rulesets that come with the game

# Where: name of the shipped ruleset for the falling notes mode; rows, details, comparison and elsewhere
# Means: the game's own timing system at one level; Rhythm Judge is its name
# Room: about 35 letters
# $level: a level code from R1 to R13
rulesets-name-rhythm-judge-lanes = Rhythm Judge ({ $level })

# Where: name of the shipped ruleset for the typing mode
# Means: the same system as rulesets-name-rhythm-judge-lanes, for typing
# Room: about 35 letters
# $level: a level code from R1 to R13
rulesets-name-rhythm-judge-typing = Rhythm Judge ({ $level }, RhythmTyper)

# Where: name of a shipped ruleset
# Means: the scoring of the game Rhythm Typer at its usual strictness; a proper name
# Room: about 35 letters
rulesets-name-typing-standard = RhythmTyper

# Where: name of the same ruleset at another strictness
# Means: the scoring of Rhythm Typer at a chosen level of judging
# Room: about 35 letters
# $level: a level code from J5 to J9
rulesets-name-typing-judged = RhythmTyper ({ $level })

# Where: name of the Official Rhythm Typer scoring preset at one overall difficulty
# Means: Rhythm Typer's own scoring rules at the given OD
# Room: about 35 letters
# $od: a number from 0 to 10
rulesets-name-official-rt = Official RT (OD { $od })

# Where: name of the rulesets that come with the game that score like the game Etterna
# Means: Etterna's scoring at one level of judging; Etterna is a proper name
# Room: about 35 letters
# $level: a level code from J4 to J9
rulesets-name-etterna = Etterna Judge ({ $level })

# Where: name of the rulesets that come with the game that score like osu!mania
# Means: that game's scoring at one difficulty setting; osu!mania is a proper name
# Room: about 35 letters
# $od: a number from 0 to 10
rulesets-name-osumania = osu!mania OD { $od }

# Where: the same name when the hit time ranges were also stretched or shrunk
# Means: osu!mania scoring with a factor applied to all windows
# Room: about 35 letters
# $od: a number from 0 to 10
# $scale: a factor such as 1.2
rulesets-name-osumania-scaled = osu!mania OD { $od } x{ $scale }

# Where: small badge for the Rhythm Judge rulesets, on rows and with plays
# Means: whose rules these are, the game's own; at most 6 characters
# Room: 6 letters
rulesets-badge-rhythm-judge = OpenRT

# Where: small badge for the Rhythm Typer scoring ruleset
# Means: its two-letter short form; at most 6 characters
# Room: 6 letters
rulesets-badge-typing = RT

# Where: small badge for the Etterna rulesets
# Means: their two-letter short form; at most 6 characters
# Room: 6 letters
rulesets-badge-etterna = ET

# Where: small badge for the osu!mania rulesets
# Means: their two-letter short form; at most 6 characters
# Room: 6 letters
rulesets-badge-osumania = OM

# Where: small badge of a player's ruleset when neither a badge nor a name is set
# Means: a stand-in short form; at most 6 characters
# Room: 6 letters
rulesets-badge-fallback = CR

# Where: description of the Rhythm Judge rulesets; the list search reads it
# Means: the game's own timing system with thirteen levels, the first the most forgiving
# Room: about 65 letters
rulesets-rhythm-judge-description = OpenRT's own timing levels, R1 (easiest) to R13 (strictest)

# Where: rulesets screen, details card, under the name of the Rhythm Typer scoring ruleset
# Means: the usual scoring of Rhythm Typer
# Room: about 65 letters
rulesets-typing-description = RhythmTyper standard scoring

# Where: rulesets screen and previews, description of the Official Rhythm Typer scoring preset
# Means: Rhythm Typer's own OD-based scoring rules
# Room: about 65 letters
rulesets-official-rt-description = Official Rhythm Typer scoring (OD 0–10)

# Where: rulesets screen, details card, under the name of an osu!mania ruleset
# Means: the scoring of osu!mania, with difficulty settings 0 to 10
# Room: about 65 letters
rulesets-osumania-description = osu!mania OD scoring (0–10)

# Where: name given to a ruleset or a timing grade that was made by copying another
# Means: tells the copy apart from its original; it becomes part of the saved name
# Room: the whole name should stay under 32 letters for a timing grade, 64 for a ruleset
# $name: the original's name
rulesets-copied-name = { $name } (Copy)

# Where: name given to a copied timing grade that had no name
# Means: a copy of a nameless grade
# Room: about 32 letters
rulesets-copied-unnamed-tier = Tier (Copy)

## The comparison screen

# Where: comparison screen, name of the screen in the top bar
# Means: the screen that puts two rulesets side by side
# Room: about 30 letters
rulesets-compare-title = Compare rulesets

# Where: comparison screen, button in the top bar and hint beside the S key
# Means: the left and right ruleset change places
# Room: about 12 letters
rulesets-exchange-sides = Swap

# Where: comparison screen, label left of the first picker
# Means: the first of the two rulesets compared
# Room: about 11 letters, one line
rulesets-side-first = Ruleset A

# Where: comparison screen, label left of the second picker
# Means: the second of the two rulesets compared
# Room: about 11 letters, one line
rulesets-side-second = Ruleset B

# Where: comparison screen, key hint strip, beside Tab
# Means: moves the keyboard to the other picker
# Room: about 16 letters
rulesets-focus-other-side = Switch picker

# Where: comparison screen, key hint strip, beside the up and down arrows
# Means: steps the focused picker to another ruleset
# Room: about 18 letters
rulesets-step-ruleset = Choose ruleset

# Where: comparison screen, line under rulesets-timing-windows
# Means: the two bars are drawn to one measure, so their widths can be compared
# Room: about 90 letters, one line
rulesets-scale-shared = Both rulesets share the same millisecond scale.

# Where: comparison screen, row of the table under the bars
# Means: the range of hit times of each ruleset
# Room: about 17 letters
rulesets-windows-short-label = Windows

# Where: comparison screen, last row of the table
# Means: how many digits after the point accuracy is shown with
# Room: about 17 letters
rulesets-decimals-label = Decimals

# Where: comparison screen, heading of the right card
# Means: a chart of the accuracy a single hit earns for timing errors from 0 to 200 milliseconds
# Room: about 45 letters, one line
rulesets-curve-heading = Accuracy curve (0 to 200 ms)

# Where: comparison screen, line under rulesets-curve-heading
# Means: the chart shows the score of one note against how far off the hit was
# Room: about 90 letters, one line
rulesets-curve-explanation = Single-hit accuracy percent by timing error.

## The ruleset editor: top bar, sections and hints

# Where: editor, name of the screen in the top bar
# Means: the screen that changes one of the player's rulesets
# Room: about 24 letters
rulesets-editor-title = Ruleset editor

# Where: editor, top bar, after the badge, when the ruleset's name field is empty
# Means: the ruleset has no name yet
# Room: about 40 letters
rulesets-ruleset-unnamed = Untitled ruleset

# Where: editor, top bar, after the badge
# Means: there are edits that are not on disk yet
# Room: the added part about 12 letters
# $name: a ruleset's name
rulesets-ruleset-unsaved = { $name } (unsaved)

# Where: editor, button in the top bar
# Means: throws away every edit since the last save
# Room: about 12 letters
rulesets-reset-changes = Revert

# Where: editor, first section in the list at the left and its heading
# Means: the basic facts and a summary of the other sections
# Room: about 28 letters
rulesets-summary-section = Overview

# Where: editor, section in the list at the left, its heading, and a card in the first section
# Means: how hits become a score, and the rules for notes, long notes and mines
# Room: about 28 letters
rulesets-scoring-section = Accuracy & mechanics

# Where: editor, section in the list at the left, its heading, and a card in the first section
# Means: letter grades for a result and awards for clearing cleanly
# Room: about 28 letters
rulesets-rewards-section = Grades & lamps

# Where: editor, line under the heading of the first section
# Means: the basic facts are edited here, and the cards lead to the other sections
# Room: about 110 letters, one line
rulesets-summary-explanation = Edit core details or jump into any section below.

# Where: editor, line under the heading of the timing grades section
# Means: each grade's name, color and whether it ends a combo are set here
# Room: about 110 letters, one line
rulesets-judgments-explanation = Customize judgment tiers, colors, and combo breaks.

# Where: editor, line under the heading of the section headed rulesets-timing-windows
# Means: the player gives, in milliseconds, how long before and after the note a press counts; a more forgiving grade can never be narrower than a harsher one
# Room: about 110 letters, one line
rulesets-windows-explanation = Set early and late hit windows in milliseconds. Outer tiers automatically enclose tighter tiers.

# Where: editor, line under the heading of the scoring section
# Means: what the section holds: the score method, which note a press takes, long notes and mines
# Room: about 110 letters, one line
rulesets-scoring-explanation = Configure accuracy scoring, note priority, hold notes, and mines.

# Where: editor, line under the heading of the grades and awards section
# Means: what the section holds: the letter grades and the clear awards
# Room: about 110 letters, one line
rulesets-rewards-explanation = Define accuracy grade badges and clear-lamp milestones.

# Where: editor, key hint strip, beside the up and down arrows
# Means: moves the keyboard from one setting line to another
# Room: about 14 letters
rulesets-choose-row = Select row

## Messages in the editor

# Where: editor, red card above the settings while something is wrong
# Means: how many problems block saving, followed by the first of them; with one problem only that problem shows
# Room: about 110 letters, one line, longer text is cut
# $count: a number such as 3
# $issue: one of the problem sentences below
rulesets-issues-summary = { $count ->
    [one] { $issue }
   *[other] Fix { $count } issues before saving: { $issue }
}

# Where: editor, card above the settings
# Means: the edits are on disk now
# Room: about 110 letters, one line
rulesets-changes-saved = Saved ruleset changes.

# Where: editor, card above the settings, failure
# Means: the file could not be written
# Room: about 110 letters, one line
rulesets-save-failed = Could not save this ruleset file.

# Where: editor, card above the settings
# Means: the edits since the last save are gone
# Room: about 110 letters, one line
rulesets-changes-reset = Reverted unsaved changes.

# Where: editor, card above the settings, after rulesets-order-rewards was pressed
# Means: letter grades and awards are now in order from easiest to hardest
# Room: about 110 letters, one line
rulesets-rewards-ordered = Sorted grades and lamps.

## Question before leaving the editor

# Where: editor, title of the dialog shown when leaving with edits not on disk
# Means: asks whether to throw the edits away
# Room: about 50 letters, one line
rulesets-confirm-drop = Discard unsaved changes?

# Where: first line of the dialog under rulesets-confirm-drop
# Means: some edits are not on disk
# Room: about 75 letters, one line
rulesets-confirm-drop-state = You have edits that have not been saved yet.

# Where: second line of the same dialog
# Means: asks whether to leave and lose them
# Room: about 75 letters, one line
rulesets-confirm-drop-question = Leave without saving them?

# Where: red button of the same dialog
# Means: leaves the editor and loses the edits
# Room: about 18 letters
rulesets-drop-changes = Discard

# Where: other button of the same dialog
# Means: closes the dialog and stays in the editor
# Room: about 18 letters
rulesets-continue-editing = Keep editing

## Problems that block saving

# Where: inside the red card of rulesets-issues-summary; same for every entry of this group
# Means: a problem without further detail; should not happen
# Room: about 80 letters
rulesets-setting-invalid = Please fix the invalid ruleset setting.

# Where: the red card
# Means: a problem the game has no sentence for
# Room: about 80 letters
rulesets-setting-unclear = Please review this ruleset setting.

# Where: the red card
# Means: the name field is empty
# Room: about 80 letters
rulesets-name-missing = Give this ruleset a name before saving.

# Where: the red card
# Means: the number of digits after the point is outside the allowed range
# Room: about 80 letters
# $minimum: 2
# $maximum: 4
rulesets-decimals-out-of-range = Accuracy decimals must be between { $minimum } and { $maximum }.

# Where: the red card
# Means: the chosen mode of play does not exist
# Room: about 80 letters
rulesets-game-mode-invalid = Choose a valid game mode for this ruleset.

# Where: the red card
# Means: there are fewer timing grades than allowed
# Room: about 80 letters
# $minimum: 2
rulesets-tiers-too-few = { $minimum ->
    [one] Keep at least { $minimum } judgment tiers.
   *[other] Keep at least { $minimum } judgment tiers.
}

# Where: the red card
# Means: a timing grade entry is absent from the file
# Room: about 80 letters
rulesets-tier-absent = One of the judgment tiers is missing.

# Where: the red card
# Means: a timing grade has an empty name
# Room: about 80 letters
rulesets-tier-name-missing = Every judgment tier needs a name.

# Where: the red card
# Means: a color is not a color code; #66E6FF is an example code and may stay
# Room: about 80 letters
rulesets-colour-invalid = Colors must be valid hex values like #66E6FF.

# Where: the red card
# Means: the time range of a grade reaches more than half a second before or after the note
# Room: about 80 letters
rulesets-windows-out-of-range = Timing windows must stay within -500 ms early to +500 ms late.

# Where: the red card
# Means: a looser grade has a narrower window than a stricter one
# Room: about 80 letters
rulesets-windows-out-of-order = Each outer timing window must enclose the tighter tiers inside it.

# Where: the red card
# Means: no timing grade can be hit at all
# Room: about 80 letters
rulesets-windows-all-missing = At least one judgment tier must have a hit window.

# Where: the red card
# Means: no method of scoring accuracy is set
# Room: about 80 letters
rulesets-accuracy-model-missing = Choose an accuracy model.

# Where: the red card
# Means: the list of point values and the list of timing grades differ in length
# Room: about 80 letters
rulesets-weights-count-wrong = Judgment weights must match the number of judgment tiers.

# Where: the red card
# Means: a point value is not a number
# Room: about 80 letters
rulesets-weights-not-numbers = Judgment weights must be valid numbers.

# Where: the red card
# Means: no timing grade earns points
# Room: about 80 letters
rulesets-weights-none-positive = At least one judgment tier must have a positive accuracy weight.

# Where: the red card
# Means: the curve's level of judging is outside the allowed range
# Room: about 80 letters
# $minimum: 4
# $maximum: 9
rulesets-strictness-out-of-range = Curve strictness must be between J{ $minimum } and J{ $maximum }.

# Where: the red card
# Means: no rule for which note a press takes
# Room: about 80 letters
rulesets-note-priority-invalid = Choose a valid note priority rule.

# Where: the red card
# Means: the penalty for pressing with no note near points to a grade that does not exist
# Room: about 80 letters
rulesets-stray-tier-missing = Ghost-tap judgment must point to an existing tier.

# Where: the red card
# Means: no rule for long notes
# Room: about 80 letters
rulesets-hold-rule-invalid = Choose a valid hold-note rule.

# Where: the red card
# Means: the forgiven time before the end of a long note is out of range
# Room: about 80 letters
rulesets-allowance-out-of-range = Hold release grace must be between 0 and 500 ms.

# Where: the red card
# Means: the file has more or fewer entries for letting go than it has timing grades
# Room: about 80 letters
rulesets-release-count-wrong = Hold release windows must match the number of judgment tiers.

# Where: the red card
# Means: a window for letting go of a long note reaches more than half a second
# Room: about 80 letters
rulesets-release-out-of-range = Hold release windows must stay within -500 ms to +500 ms.

# Where: the red card
# Means: a looser release window is narrower than a stricter one
# Room: about 80 letters
rulesets-release-out-of-order = Outer hold release windows must enclose tighter release windows.

# Where: the red card
# Means: release is judged, but no release window exists
# Room: about 80 letters
rulesets-release-all-missing = At least one hold release window must be active.

# Where: the red card
# Means: the grade given for letting go too early does not exist
# Room: about 80 letters
rulesets-early-release-tier-missing = Dropped hold penalty must point to an existing judgment tier.

# Where: the red card
# Means: the grade given for holding too long does not exist
# Room: about 80 letters
rulesets-late-release-tier-missing = Overheld penalty must point to an existing judgment tier.

# Where: the red card
# Means: the file lacks the block for mines
# Room: about 80 letters
rulesets-mine-settings-missing = Mine settings are missing.

# Where: the red card
# Means: the timing range around a mine is out of range
# Room: about 80 letters
rulesets-mine-window-range = Mine hit window must be between 0 and 500 ms.

# Where: the red card
# Means: hitting a mine would add points, which is not allowed
# Room: about 80 letters
rulesets-mine-penalty-positive = Mine penalty points must be zero or negative.

# Where: the red card
# Means: a letter grade entry is absent from the file
# Room: about 80 letters
rulesets-grade-absent = One of the grade rows is missing.

# Where: the red card
# Means: a letter grade has an empty name
# Room: about 80 letters
rulesets-grade-name-missing = Every grade needs a name.

# Where: the red card
# Means: the accuracy needed for a letter grade is below nothing or above the whole
# Room: about 80 letters
rulesets-grade-limit-range = Grade thresholds must be between 0% and 100%.

# Where: the red card
# Means: a clear award entry is absent from the file
# Room: about 80 letters
rulesets-award-absent = One of the lamp rules is missing.

# Where: the red card
# Means: a clear award has an empty name
# Room: about 80 letters
rulesets-award-name-missing = Every lamp needs a name.

# Where: the red card
# Means: a clear award uses a condition that does not exist
# Room: about 80 letters
rulesets-award-rule-invalid = Choose a valid lamp rule type.

# Where: the red card
# Means: the allowed count of an award is below zero
# Room: about 80 letters
rulesets-award-limit-negative = Lamp thresholds cannot be negative.

# Where: the red card
# Means: an award points to a timing grade that does not exist
# Room: about 80 letters
rulesets-award-tier-missing = Lamp tier target must point to an existing judgment tier.

# Where: the red card
# Means: the short badge is too long or holds characters that cannot be drawn
# Room: about 80 letters
# $minimum: 1
# $maximum: 6
rulesets-short-badge-invalid = Abbreviation must be { $minimum } to { $maximum } printable characters.

# Where: the red card
# Means: a level of judging has an empty or too long name
# Room: about 80 letters
# $maximum: 16
rulesets-level-name-invalid = { $maximum ->
    [one] Every strictness level needs a short label (1 to { $maximum } characters).
   *[other] Every strictness level needs a short label (1 to { $maximum } characters).
}

# Where: the red card
# Means: the stretch factor of a level of judging is out of range
# Room: about 80 letters
# $minimum: 0.05
# $maximum: 5
rulesets-level-scale-range = Strictness level scale must be between { $minimum }x and { $maximum }x.

# Where: the red card
# Means: two levels of judging share a name
# Room: about 80 letters
rulesets-level-name-repeated = Strictness level labels must be unique.

## Editor: basic facts

# Where: editor, first section, text field; the description sits under the name, the placeholder fills the empty field
# Means: the ruleset's name, at most 64 letters
# Room: name about 50 letters, description about 120, one line each
# .description
# Where: editor, the line under the name of rulesets-ruleset-name
# Means: says where the name shows
# Room: about 120 letters, one line
# .placeholder
# Where: editor, grey text in the empty field of rulesets-ruleset-name
# Means: asks the player to type a name
# Room: about 50 letters, one line
rulesets-ruleset-name = Ruleset name
    .description = Shown on the Rulesets screen and in results.
    .placeholder = Enter a name…

# Where: editor, first section, text field; also a fact in the details card of the rulesets screen
# Means: a badge of 1 to 6 characters, saved in capitals; an empty field uses one made from the name
# Room: name about 17 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-short-badge
# Means: says that the badge may stay empty, how long it may be, and where it shows
# Room: about 120 letters, one line
rulesets-short-badge = Abbreviation
    .description = Optional 1 to 6 character badge shown with the ruleset's name.

# Where: editor, first section, text field
# Means: free text from the player about this ruleset, at most 160 characters, may stay empty
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-about-field
# Means: says what to write there: how the ruleset scores
# Room: about 120 letters, one line
# .placeholder
# Where: editor, grey text in the empty field of rulesets-about-field
# Means: the field may stay empty
# Room: about 50 letters, one line
rulesets-about-field = Description
    .description = Short note describing how this ruleset scores.
    .placeholder = Optional description…

# Where: editor, first section, dropdown
# Means: picks whether the ruleset is used with falling notes, typing, or both; the choices are rulesets-mode-target-any, common-lane-mode and common-typing-mode
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-mode-target
# Means: says that the choice sets the mode the ruleset is for
# Room: about 120 letters, one line
rulesets-mode-target = Game mode
    .description = Which game mode this ruleset targets.

# Where: choice of rulesets-mode-target; also the mode chip and fact for such a ruleset on the rulesets screen
# Means: the ruleset works in both kinds of play
# Room: about 14 letters on the chip
rulesets-mode-target-any = All modes

# Where: editor, first section, slider from 2 to 4
# Means: how many digits after the point accuracy is shown with
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-accuracy-decimals
# Means: says that the number sets the digits of accuracy figures
# Room: about 120 letters, one line
rulesets-accuracy-decimals = Accuracy decimals
    .description = Number of decimal places shown for accuracy percentages.

## Editor: levels of judging

# Where: editor, first section, heading above the fields of the chosen level
# Means: which level is being edited, out of how many
# Room: about 50 letters
# $number: such as 2
# $count: such as 6
rulesets-level-heading = Selected strictness level ({ $number } of { $count })

# Where: editor, field under rulesets-level-heading
# Means: what the level is called on its button, at most 16 characters; the first two examples are codes, the last is a word a player might pick
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-level-label
# Means: says that the field names the level's button, with examples
# Room: about 120 letters, one line
# .placeholder
# Where: editor, grey text in the empty field of rulesets-level-label
# Means: asks the player to type the level's name
# Room: about 50 letters, one line
rulesets-level-label = Level label
    .description = Short chip label (for example L1, J6, Strict).
    .placeholder = Level label…

# Where: editor, slider under rulesets-level-heading, from 0.10 to 2.00
# Means: a factor that makes this level more forgiving above 1 and harder below 1
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-level-scale
# Means: says which windows the factor stretches
# Room: about 120 letters, one line
rulesets-level-scale = Level window scale
    .description = Scales timing and release windows for this strictness level.

# Where: editor, value of rulesets-level-scale
# Means: how many times the normal window width
# Room: about 8 letters
# $scale: a number such as 0.85
rulesets-level-scale-value = { $scale }x

# Where: editor, first section, label left of the row of level chips
# Means: the levels of judging of this ruleset
# Room: about 10 letters
rulesets-levels-label = Levels

# Where: editor, button at the right of the level chips
# Means: makes one more level of judging
# Room: about 13 letters
rulesets-add-level = + Add level

# Where: editor, in place of the level chips
# Means: the ruleset has no extra levels of judging, only its own values
# Room: about 40 letters
rulesets-levels-empty = None (single level)

# Where: editor, first chip before the level chips
# Means: the ruleset's own values with no level applied
# Room: about 10 letters
rulesets-level-unscaled = Base

# Where: editor, chip of one level of judging
# Means: the level's name and its stretch factor
# Room: about 16 letters
# $label: the level's name, such as J6
# $scale: a number such as 0.85
rulesets-level-chip = { $label } ({ $scale }x)

# Where: editor, section headed rulesets-timing-windows, label left of the level chips
# Means: the chips change which level the bar below shows
# Room: about 20 letters
rulesets-shown-level = Preview level

## Editor: timing grades

# Where: editor, timing grades section, heading above the fields
# Means: which grade is being edited, counted from the strictest
# Room: about 40 letters
# $number: such as 2
# $count: such as 6
rulesets-tier-heading = Tier { $number } of { $count }

# Where: stands in for the name of a timing grade that has none, on chips, bars, rows and lists
# Means: the grade at this position
# Room: about 16 letters
# $number: such as 2
rulesets-tier-unnamed = Tier { $number }

# Where: editor, name of a settings line when two timing grades share a name
# Means: the shared name followed by the grade's position
# Room: about 40 letters
# $name: a grade's name
# $number: such as 3
rulesets-tier-repeated = { $name } ({ $number })

# Where: editor, timing grades section, text field
# Means: the word the player sees for this grade, at most 32 characters
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-tier-name
# Means: says where the grade's name shows
# Room: about 120 letters, one line
# .placeholder
# Where: editor, grey text in the empty field of rulesets-tier-name
# Means: asks the player to type the grade's name
# Room: about 50 letters, one line
rulesets-tier-name = Tier name
    .description = Label shown on judgments and results.
    .placeholder = Judgment name…

# Where: editor, the line under the name of rulesets-tier-name, for the last timing grade in the list
# Means: says that this grade also counts the notes that were not hit, and that it cannot be removed
# Room: about 120 letters, one line
rulesets-last-tier-description = Notes you do not hit count here, so this tier cannot be removed.

# Where: editor, timing grades section, color field
# Means: the grade's own tint everywhere the grade is drawn
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-tier-colour
# Means: says where the color is used
# Room: about 120 letters, one line
rulesets-tier-colour = Tier color
    .description = Color used on the timing bar, results, and judgment display.

# Where: editor, timing grades section, switch
# Means: getting this grade ends the current combo
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-tier-combo-reset
# Means: says what the switch does to the combo
# Room: about 120 letters, one line
rulesets-tier-combo-reset = Breaks combo
    .description = Reset combo to zero when a note lands on this tier.

# Where: editor, timing grades section, switch
# Means: off makes the grade one that is only given when the note is not hit at all
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-tier-window-enabled
# Means: says when to switch it off
# Room: about 120 letters, one line
rulesets-tier-window-enabled = Has timing window
    .description = Disable for an automatic miss tier with no hit window.

# Where: editor, button at the right of the grade chips
# Means: adds a second copy of the selected timing grade right after it
# Room: about 13 letters
rulesets-copy-tier = Duplicate

## Editor: how far off each grade reaches

# Where: editor, section headed rulesets-timing-windows, heading above the sliders
# Means: the sliders set how far before and after the note each grade reaches, in milliseconds
# Room: about 60 letters
rulesets-windows-heading = Early and late hit windows (ms)

# Where: editor, line under the name of each grade's pair of sliders; the name of the line is the grade's name
# Means: the first slider is the time before the note, the second the time after it, from 0 to 500 milliseconds each
# Room: about 80 letters, one line
rulesets-window-sliders-explanation = Left slider sets early ms; right slider sets late ms.

# Where: editor, value of the second slider of a pair
# Means: a time after the note
# Room: about 9 letters
# $ms: a number such as 45
rulesets-late-value = +{ $ms } ms

## Editor: accuracy and note rules

# Where: editor, scoring section, dropdown
# Means: how hits turn into accuracy; its choices are the two entries below
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-accuracy-model
# Means: says what the two choices score by
# Room: about 120 letters, one line
rulesets-accuracy-model = Accuracy model
    .description = Score with fixed judgment weights or a continuous timing curve.

# Where: choice of rulesets-accuracy-model; also a summary on rows, cards and comparison
# Means: each timing grade is worth a fixed number of points
# Room: about 28 letters
rulesets-accuracy-model-points = Weighted judgments

# Where: choice of rulesets-accuracy-model
# Means: points fall smoothly as the hit gets further from the note
# Room: about 28 letters
rulesets-accuracy-model-curve = Continuous curve

# Where: editor, scoring section, slider from J4 to J9, shown with the curve method
# Means: how demanding the accuracy curve is; J4 is the usual level and J9 the hardest
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-curve-strictness
# Means: says what the level changes and how far it goes
# Room: about 120 letters, one line
rulesets-curve-strictness = Curve strictness
    .description = Judge level scaling the continuous accuracy curve (J4 standard to J9 strictest).

# Where: editor, scoring section, one slider per timing grade from -500 to 500, shown with the point method
# Means: what a single press of that grade is worth. The name of the line holds the grade's name
# Room: name about 50 letters, description about 120
# $tier: a timing grade's name
# .description
# Where: editor, the line under the name of rulesets-tier-weight
# Means: says that the slider gives the points of the grade
# Room: about 120 letters, one line
rulesets-tier-weight = { $tier } weight
    .description = Accuracy points awarded for this judgment tier.

# Where: editor, scoring section, heading
# Means: rules for how presses are matched to notes
# Room: about 40 letters
rulesets-press-rules-heading = Hit mechanics

# Where: editor, scoring section, dropdown; its choices are the two entries below
# Means: settles whom a key stroke belongs to when notes in one column are very close
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-note-priority
# Means: says when the choice matters: two notes of one lane that overlap
# Room: about 120 letters, one line
rulesets-note-priority = Note priority
    .description = Which note receives a press when two notes overlap in the same lane.

# Where: choice of rulesets-note-priority
# Means: the older note gets the press and later ones wait until it is done
# Room: about 28 letters
rulesets-note-priority-oldest = Earliest note (with lock)

# Where: choice of rulesets-note-priority
# Means: the note closest in time gets the press
# Room: about 28 letters
rulesets-note-priority-closest = Nearest note

# Where: editor, scoring section, dropdown; choices are common-switch-off and every timing grade name
# Means: the grade given for a press while no note is close enough to hit
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-stray-press-penalty
# Means: says which presses are punished and that punishing them is a choice
# Room: about 120 letters, one line
rulesets-stray-press-penalty = Ghost tap penalty
    .description = Optionally penalize presses when no note is inside any hit window.

## Editor: long notes

# Where: editor, scoring section, dropdown under rulesets-holds-label; its choices are the three entries below
# Means: what a long note asks of the player after the first press
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-hold-style
# Means: says what each of the three choices asks
# Room: about 120 letters, one line
rulesets-hold-style = Hold style
    .description = Keep holds pressed through the tail, judge releases separately, or penalize drops.

# Where: choice of rulesets-hold-style; also the fallback summary of long note rules
# Means: it is enough to stay pressed to the end
# Room: about 28 letters
rulesets-hold-style-stay-down = Keep held

# Where: choice of rulesets-hold-style; also a summary on details and comparison
# Means: letting go gets a timing grade of its own
# Room: about 28 letters
rulesets-hold-style-graded-release = Timed release

# Where: choice of rulesets-hold-style
# Means: only the first press is graded, and letting go early costs a penalty
# Room: about 28 letters
rulesets-hold-style-start-only = Head or drop penalty

# Where: editor, slider from 0 to 500 milliseconds
# Means: the time before the end of a long note in which letting go is forgiven
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-early-release-allowance
# Means: says how early a long note may be let go
# Room: about 120 letters, one line
rulesets-early-release-allowance = Release grace
    .description = How early a hold can be released without dropping.

# Where: editor, dropdown of timing grade names
# Means: the grade given when a long note is let go too early
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-early-release-judgment
# Means: says when the grade is given
# Room: about 120 letters, one line
rulesets-early-release-judgment = Dropped hold judgment
    .description = Judgment assigned when a hold note is dropped early.

# Where: editor, dropdown of timing grade names
# Means: the grade given when the key stays down too long
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-late-release-judgment
# Means: says when the grade is given
# Room: about 120 letters, one line
rulesets-late-release-judgment = Overheld judgment
    .description = Judgment assigned when a hold note is held past the release window.

# Where: editor, name of the pair of sliders for letting go, one per timing grade
# Means: the window for letting go at the end of a long note for that grade
# Room: about 50 letters
# $tier: a timing grade's name, or rulesets-tier-repeated
rulesets-release-row = { $tier } release

# Where: editor, line under the name in rulesets-release-row
# Means: the sliders set the milliseconds before and after the end of a long note
# Room: about 80 letters, one line
rulesets-release-sliders-explanation = Hold tail release window (early and late ms).

## Editor: mines

# Where: editor, scoring section, switch under rulesets-mines-label
# Means: pressing a lane while a mine is close counts against the player
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-mines-enabled
# Means: says when a mine counts
# Room: about 120 letters, one line
rulesets-mines-enabled = Mines enabled
    .description = Judge mine notes when a lane is pressed inside the mine window.

# Where: editor, slider from 0 to 500 milliseconds
# Means: how close in time to a mine a press sets it off
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-mine-window
# Means: says what the time range around a mine does
# Room: about 120 letters, one line
rulesets-mine-window = Mine hit window
    .description = Timing range around a mine that triggers a hit.

# Where: editor, slider from -500 to 0
# Means: what setting off a mine costs; the number is never positive
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-mine-penalty
# Means: says that the points are taken away, so the number is zero or below
# Room: about 120 letters, one line
rulesets-mine-penalty = Mine penalty
    .description = Accuracy points subtracted when hitting a mine (zero or negative).

# Where: editor, switch
# Means: setting off a mine ends the current combo
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-mine-combo-reset
# Means: says what the switch does to the combo
# Room: about 120 letters, one line
rulesets-mine-combo-reset = Mine breaks combo
    .description = Reset combo to zero when hitting a mine.

## Editor: letter grades

# Where: editor, grades section, label left of the grade chips
# Means: the letter grades of the ruleset
# Room: about 8 letters
rulesets-grades-label = Grades

# Where: editor, button right of the grade chips
# Means: makes one more letter grade
# Room: about 9 letters
rulesets-add-grade = + Grade

# Where: editor, button at the far right of the grade chips
# Means: puts letter grades and awards in order from easiest to hardest
# Room: about 15 letters
rulesets-order-rewards = Sort order

# Where: editor, heading above the fields of the chosen letter grade
# Means: which letter grade is being edited, out of how many
# Room: about 50 letters
# $number: such as 2
# $count: such as 7
rulesets-grade-heading = Selected grade ({ $number } of { $count })

# Where: editor, text field
# Means: the letters that stand for this grade after a play, at most 16 characters
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-grade-name
# Means: says where the grade shows
# Room: about 120 letters, one line
# .placeholder
# Where: editor, grey text in the empty field of rulesets-grade-name
# Means: asks the player to type the grade's name
# Room: about 50 letters, one line
rulesets-grade-name = Grade name
    .description = Badge text shown on results and song select.
    .placeholder = Grade name…

# Where: editor, slider from 0 to 100 percent
# Means: the score a result needs at least to get this letter
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-grade-minimum
# Means: says that the number is the least accuracy that earns the grade
# Room: about 120 letters, one line
rulesets-grade-minimum = Minimum accuracy
    .description = Lowest accuracy percent that earns this grade.

# Where: editor, color field
# Means: the tint of this letter on screen
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-grade-colour
# Means: says where the color is used
# Room: about 120 letters, one line
rulesets-grade-colour = Grade color
    .description = Badge accent color for this grade.

## Editor: clear awards

# Where: editor, grades section, label left of the award chips
# Means: the awards for clearing a song cleanly; each is a small colored mark
# Room: about 8 letters
rulesets-awards-label = Lamps

# Where: editor, button right of the award chips
# Means: makes one more clear award
# Room: about 9 letters
rulesets-add-award = + Lamp

# Where: editor, heading above the fields of the chosen award
# Means: which award is being edited, out of how many
# Room: about 50 letters
# $number: such as 2
# $count: such as 5
rulesets-award-heading = Selected lamp ({ $number } of { $count })

# Where: editor, text field
# Means: the award's short code, at most 16 characters; the examples are common-award-unbroken, common-award-top-three and common-award-top-two
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-award-name
# Means: says that the field is the award's short code, with examples
# Room: about 120 letters, one line
# .placeholder
# Where: editor, grey text in the empty field of rulesets-award-name
# Means: asks the player to type the award's name
# Room: about 50 letters, one line
rulesets-award-name = Lamp name
    .description = Clear-lamp label (for example FC, GFC, PFC).
    .placeholder = Lamp name…

# Where: editor, dropdown; its choices are the two entries below
# Means: what is counted to decide whether the award is earned
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-award-rule
# Means: says what each of the two choices counts
# Room: about 120 letters, one line
rulesets-award-rule = Lamp rule
    .description = Evaluate against combo breaks or counts at/worse than a chosen judgment.

# Where: choice of rulesets-award-rule
# Means: counts how often the combo was lost
# Room: about 28 letters
rulesets-award-rule-breaks = Max combo breaks

# Where: choice of rulesets-award-rule
# Means: counts how many notes got the chosen grade or one below it
# Room: about 28 letters
rulesets-award-rule-tier = Max hits at or worse than tier

# Where: editor, slider from 0 to 100
# Means: the limit for what rulesets-award-rule counts before the award is lost
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-award-limit
# Means: says what the number is the highest count of
# Room: about 120 letters, one line
rulesets-award-limit = Maximum count
    .description = Highest allowed combo breaks or hits at/worse than the chosen tier.

# Where: editor, dropdown of timing grade names, shown for rulesets-award-rule-tier
# Means: the grade from which hits are counted, worse ones included
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-award-tier
# Means: says when the chosen grade is used
# Room: about 120 letters, one line
rulesets-award-tier = Target judgment
    .description = Judgment tier checked when using a judgment-count lamp rule.

# Where: editor, color field
# Means: color of the award's mark
# Room: name about 50 letters, description about 120
# .description
# Where: editor, the line under the name of rulesets-award-colour
# Means: says where the color is used
# Room: about 120 letters, one line
rulesets-award-colour = Lamp color
    .description = Color used for this clear-lamp indicator.
