## Menu at the left edge

# Where: left edge of the screen, first button under the logo; its name shows under the icon, or on hover when the menu shows pictures without names
# Means: goes to the screen where a song is chosen and started
# Room: about 8 letters, one line
sidebar-choose-song = Play

# Where: left edge of the screen, second button; name under the icon or on hover
# Means: opens the screen that plays music without a game
# Room: about 8 letters, one line; may need to match the title of the screen it opens
sidebar-open-music = Music

# Where: left edge of the screen, button under the one of common-music-screen; name under the icon or on hover; only in a game with a map server
# Means: opens the screen that searches and downloads maps
# Room: about 8 letters, one line; may need to match the title of the screen it opens
sidebar-open-maps = Get Maps

# Where: left edge of the screen, third button; name under the icon or on hover
# Means: opens the player's own page with rating and history
# Room: about 8 letters, one line; may need to match the title of the page it opens
sidebar-open-profile = Profile

# Where: left edge of the screen, fourth button; name under the icon or on hover
# Means: opens the part of the settings panel where songs, skins and settings from files and other games are brought in
# Room: about 8 letters, one line; may need to match the name of that part of the panel
sidebar-add-files = Import

# Where: left edge of the screen, fifth button; name under the icon or on hover
# Means: opens the screen of the rulesets, which say how hits are judged and scored
# Room: about 8 letters, one line; may need to match the title of the screen it opens
sidebar-open-rulesets = Rulesets

# Where: left edge of the screen, sixth button; name under the icon or on hover
# Means: opens the part of the settings panel where the looks of the game are chosen
# Room: about 8 letters, one line; may need to match the name of that part of the panel
sidebar-open-skins = Skins

# Where: button at the bottom of the left edge (name under the icon or on hover), and the Ctrl+O key hint at the bottom of Song Select
# Means: opens the settings panel
# Room: about 8 letters, one line; may need to match the title of the panel
sidebar-open-settings = Settings

## Header: mode tabs

# Where: header at the top, last tab after the mode tabs, with a small arrow; only when the header cannot hold every mode
# Means: opens the list of the modes that have no tab of their own
# Room: about 8 letters, one line
sidebar-show-other-modes = More

# Where: header, a small heading in the list behind sidebar-show-other-modes, over the layouts with one number of lanes
# Means: the modes under it have this many lanes and share their songs
# Room: about 14 letters, one line; the number of songs stands to its right
# $lanes: number of lanes, 2 or more, such as 8
sidebar-lanes-heading = { $lanes } lanes

# Where: header, a small heading in the list under the chosen mode tab, over one switch for each other layout
# Means: a switch that is on adds the songs made for that layout to the list of the layout in use
# Room: about 14 letters, one line
sidebar-also-show = Also show

## Header: music player

# Where: header, inside the music player in the middle, in place of a title and artist
# Means: the music player holds no song
# Room: about 35 letters, one line; cut with an ellipsis on a narrow window
sidebar-player-empty = Nothing to play

## Header: mods

# Where: header, the button of common-open-modifiers while at least one mod is on
# Means: shows which mods are on; a click opens the mod menu
# Room: about 22 letters in all, one line; cut with an ellipsis when longer
# $mods: short mod names separated by commas, such as MR, NL
sidebar-mods-active = Mods · { $mods }

## Header: speed control

# Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at normal speed
# Means: tells the player that the mouse wheel or the minus and equals keys change the speed
# Room: about 34 letters, one line
sidebar-speed-step-tip = Scroll or press - / = to adjust

# Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at a speed other than normal
# Means: clicking the speed number returns playback to normal speed
# Room: about 30 letters, one line
# $speed: common-speed-factor at normal speed, such as 1.00x
sidebar-speed-reset-tip = Click to reset to { $speed }

# Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at the slowest speed
# Means: the speed cannot go any slower
# Room: about 30 letters, one line
# $speed: common-speed-factor at the lowest speed, such as 0.50x
sidebar-speed-minimum-tip = Minimum speed ({ $speed })

# Where: floating tip under the speed control in the header of Song Select, while the pointer is over it at the fastest speed
# Means: the speed cannot go any faster
# Room: about 30 letters, one line
# $speed: common-speed-factor at the highest speed, such as 2.00x
sidebar-speed-maximum-tip = Maximum speed ({ $speed })

## Header: the player's card

# Where: header, top right, second line of the card with the picture and name of the player
# Means: the current mode and the player's one rating in it
# Room: about 20 characters, one line, equal-width letters; cut when longer
# $mode: name of the mode, such as 4K
# $rating: a number with two decimals, such as 14.82
sidebar-player-rating = { $mode } · { $rating } RT

# Where: header, the same line as sidebar-player-rating
# Means: the player has no rating in the current mode
# Room: about 20 characters, one line, equal-width letters
# $mode: name of the mode, such as 7K
sidebar-player-rating-missing = { $mode } · Unrated

## Header: button that shows the rules in use

# Where: header, button with a small arrow left of common-open-modifiers, while osu!mania rules are in use
# Means: plays are judged by osu!mania rules at this overall difficulty; a click opens the panel to change it
# Room: about 25 letters, one line; cut with an ellipsis when longer
# $od: common-od-value, such as OD 8
sidebar-rules-osu = osu!mania · { $od }

# Where: header, the same button in the typing mode
# Means: which rules judge a play in the typing mode
# Room: about 25 letters, one line
# $rules: common-rhythm-judge-level (such as R7), common-od-value, or common-chart-own-rules
sidebar-rules-typing = RhythmTyper · { $rules }

# Where: header, the same button in a key mode while Rhythm Judge rules are in use
# Means: plays are judged by Rhythm Judge, the game's own timing levels
# Room: about 25 letters, one line
# $level: common-rhythm-judge-level, such as R7
sidebar-rules-rhythm-judge = Rhythm Judge · { $level }

# Where: header, the same button in a key mode while Etterna rules are in use
# Means: plays are judged as in Etterna at this judge level
# Room: about 25 letters, one line
# $level: common-judge-level, such as J4
sidebar-rules-etterna = Etterna · { $level }

## Panel of the judging rules, under that button

# Where: heading at the top left of the panel
# Means: the panel chooses how hits are judged and what they are worth
# Room: about 24 letters, one line
sidebar-judging-rules = Scoring System

# Where: top right of the panel, beside sidebar-judging-rules
# Means: the current mode and how many rulesets the game has in all
# Room: about 24 letters, one line
# $mode: name of the mode, such as 4K
# $count: a number, such as 9
sidebar-judging-rules-count = { $mode } · { $count ->
    [one] { $count } installed
   *[other] { $count } installed
}

# Where: first of the tabs in the panel
# Means: shows the choices of Rhythm Judge, the game's own timing levels
# Room: about 16 letters; cut with an ellipsis when longer
sidebar-show-rhythm-judge-rules = Rhythm Judge

# Where: second of the tabs in the panel, RhythmTyper mode only
# Means: switches to Official Rhythm Typer scoring and OD controls
# Room: about 16 letters; cut with an ellipsis when longer
sidebar-show-official-rt-rules = Official RT

# Where: Official RT tab of the scoring panel, toggle row under the OD chips
# Means: when on, faster playback tightens hit windows and slower playback widens them, matching Rhythm Typer
# Room: about 24 letters, one line
sidebar-speed-scales-od = Speed scales OD

# Where: right side of sidebar-speed-scales-od when playback speed differs from normal
# Means: shows the active speed and the effective OD it produces
# Room: about 20 characters, equal-width letters
# $speed: playback speed, such as 1.50x
# $od: effective OD with one decimal, such as 9.8
sidebar-speed-scaled-od-preview = { $speed } → OD { $od }

# Where: Official RT tab of the scoring panel, bottom right under the timing bar
# Means: how far off a hold release may be for a Perfect in Official Rhythm Typer
# Room: about 24 characters, equal-width letters
# $ms: milliseconds with one decimal, such as 48.0
sidebar-official-hold-release-window = Hold release ±{ $ms } ms

# Where: second of the tabs in the panel, key modes only
# Means: shows the choices that judge as Etterna does, with its judge levels
# Room: about 16 letters; cut with an ellipsis when longer
sidebar-show-etterna-rules = Etterna (J4–J9)

# Where: third of the tabs in the panel, key modes only
# Means: shows the choices that judge as osu!mania does, by overall difficulty
# Room: about 16 letters; cut with an ellipsis when longer
sidebar-show-osu-rules = osu!mania (OD)

# Where: line under the tabs, on the Rhythm Judge tab, above the level buttons numbered 1 to 13
# Means: which end of the thirteen levels is lenient and which is tight
# Room: about 55 letters, one line
sidebar-rhythm-judge-levels-range = R1 is the easiest, R13 the strictest.

# Where: wide button at the top of the osu!mania tab, with common-od-value of the chart at its right
# Means: judges each chart at its own overall difficulty instead of one chosen number
# Room: about 40 letters, one line
sidebar-choose-chart-od = Use chart's OD

# Where: osu!mania tab, bottom left under the coloured bar of hit time ranges
# Means: how far off a hit may be to earn the best osu!mania judgement
# Room: about 22 characters, equal-width letters
# $ms: milliseconds with one decimal, such as 40.0
sidebar-top-window = 300 ±{ $ms } ms

# Where: osu!mania tab, bottom right under the coloured bar of hit time ranges
# Means: how far off the end of a long note may be for the best judgement
# Room: about 24 characters, equal-width letters
# $ms: milliseconds with one decimal, such as 60.0
sidebar-hold-end-window = LN release ±{ $ms } ms

# Where: Rhythm Judge and Etterna tabs, left and right under the coloured bar of hit time ranges
# Means: how far off a hit may be for one judgement; shown for the tightest and the widest one
# Room: about 24 characters, equal-width letters
# $judgement: name of a judgement, such as common-first-tier, or a name from a player's own ruleset
# $ms: milliseconds, such as 22.5
sidebar-judgement-window = { $judgement } ±{ $ms } ms

# Where: button at the bottom left of the panel
# Means: opens the screen with every ruleset, where they can be edited and compared
# Room: about 30 letters, one line
# $count: how many rulesets there are, such as 9
sidebar-open-all-rulesets = { $count ->
    [one] Manage all ({ $count })…
   *[other] Manage all ({ $count })…
}

## Key hints at the bottom of Song Select

# Where: row of key hints, after the F3 key cap
# Means: the key moves to the next way of ordering the song list
# Room: about 14 letters, one line
sidebar-change-order = Sort

# Where: row of key hints, after the F5 key cap
# Means: the key loads the song folders again, for songs added or removed while the game runs
# Room: about 14 letters, one line
sidebar-reload-library = Refresh

# Where: row of key hints, after the Ctrl+Tab key cap; only with more than one mode tab
# Means: the key goes to the next mode
# Room: about 14 letters, one line
sidebar-switch-mode = Mode

# Where: row of key hints at the bottom of Song Select, after the -/= key cap
# Means: the keys make the song slower or faster
# Room: about 14 letters, one line
sidebar-change-speed = Speed
