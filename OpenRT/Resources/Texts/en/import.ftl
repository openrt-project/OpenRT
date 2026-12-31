## A settings file from Rhythm Typer

# Where: title bar of the system's file window opened by settings-choose-settings-file
# Means: what the window is asking for
# Room: about 50 letters, one line
import-settings-window-title = Import Rhythm Typer settings

# Where: the file type list of that system file window
# Means: names the kind of file shown (.json)
# Room: about 30 letters, one line
import-settings-file-kind = Settings files

## Skins

# Where: title bar of the system's file window for picking a skin, from settings-add-skin-file and from the skin editor
# Means: what the window is asking for
# Room: about 50 letters, one line
import-skin-window-title = Import skin

# Where: the file type list of the system's file window for picking a skin, from the settings row or the skin editor
# Means: names the kind of file shown (.rts, .orts, .zip)
# Room: about 30 letters, one line
import-skin-file-kind = Skin files

# Where: toast under import-notice-title, when the skin button is pressed on a system without a file window
# Means: the player has to drag the skin onto the game window instead
# Room: wraps, about 45 letters a line
import-skin-drag-instruction = Drop the skin file onto the window.

# Where: toast after a skin file was brought in from the file window or in the skin editor
# Means: the skin is now installed
# Room: wraps, about 45 letters a line
# $file: such as my-skin.zip
import-skin-added = { $file } added

# Where: toast under import-failure-title after a skin was picked in the file window
# Means: the file could not be read as a skin; the player needs another file
# Room: wraps, about 45 letters a line
# $file: such as my-skin.zip
import-skin-unusable = { $file } is not a valid skin

## Files that skins are made of

# Where: title bar of the system's file window opened by skins-choose-file
# Means: which part of the skin the picked file is for
# Room: about 50 letters, one line
# $element: the name of the skin editor row
import-element-window-title = Choose file: { $element }

# Where: the file type list of that window when a picture is wanted
# Means: names the kind of file shown
# Room: about 30 letters, one line
import-picture-type-filter = Image files

# Where: the file type list of that window when a sound is wanted
# Means: names the kind of file shown
# Room: about 30 letters, one line
import-sound-type-filter = Sound files

## The player's picture

# Where: title bar of the system's file window for the player's picture, opened by settings-choose-picture-file
# Means: what the window is asking for
# Room: about 50 letters, one line
import-picture-window-title = Choose avatar

# Where: the file type list of that window
# Means: names the kind of file shown
# Room: about 30 letters, one line
import-picture-window-filter = Images

# Where: toast under settings-profile-picture
# Means: the named picture is now the player's picture
# Room: wraps, about 45 letters a line
# $file: such as me.png
import-picture-chosen = { $file } selected

# Where: toast under import-failure-title
# Means: the picked file could not be read as a picture; only the three named formats work
# Room: wraps, about 45 letters a line
# $file: such as me.gif
import-picture-unreadable = { $file } is not a valid PNG, JPEG or WebP image.

## Folders of songs

# Where: title bar of the system's folder window opened by settings-add-song-folder or song-select-add-folder
# Means: what the window is asking for
# Room: about 50 letters, one line
import-folder-window-title = Choose song folder

# Where: toast under settings-group-song-folders
# Means: the folder is now connected and its songs are read
# Room: wraps, about 45 letters a line
# $folder: the last part of the folder's path, such as Songs
import-song-folder-added = { $folder } added

# Where: toast under settings-group-song-folders with the button common-take-back-change; the key Ctrl+Z does the same
# Means: the folder is no longer connected; its files are untouched
# Room: about 50 letters, one line
# $folder: the last part of the folder's path, such as Songs
import-song-folder-removed = { $folder } removed

# Where: warning toast under settings-group-song-folders
# Means: the picked folder does not exist
# Room: wraps, about 45 letters a line
import-song-folder-missing = That folder could not be found.

# Where: toast under settings-group-song-folders
# Means: the picked folder was connected earlier, so nothing changes
# Room: wraps, about 45 letters a line
import-song-folder-duplicate = That folder is already added.

# Where: warning toast under settings-group-song-folders
# Means: the folder is not connected, because the list of folders in the game's own data could not be opened or saved: mostly a full disk or one that takes no changes
# Room: wraps, about 45 letters a line, 3 lines at most
# $folder: the last part of the folder's path, such as Songs
import-song-folder-add-failed = { $folder } could not be added to your song folder list. The drive OpenRT saves to may be full or read-only.

# Where: warning toast under settings-group-song-folders
# Means: the folder is still connected, because the list of folders in the game's own data could not be opened or saved: mostly a full disk or one that takes no changes
# Room: wraps, about 45 letters a line, 3 lines at most
# $folder: the last part of the folder's path, such as Songs
import-song-folder-remove-failed = { $folder } could not be removed from your song folder list. The drive OpenRT saves to may be full or read-only.

# Where: warning toast under settings-group-song-folders, after the game has started
# Means: the saved list of connected folders is damaged; what could be read of it is used, the rest is left out, and no song file is touched
# Room: wraps, about 45 letters a line, 3 lines at most
import-song-folders-unreadable = Your song folder list could not be read completely. Nothing was deleted. Add any missing folders again in Settings.

# Where: title bar of the system's folder window opened by settings-choose-osu-lazer-folder
# Means: what the window is asking for: the folder in which the game osu!lazer keeps its songs
# Room: about 50 letters, one line
import-osu-lazer-window-title = Choose osu!lazer data folder

# Where: warning toast under settings-osu-lazer-library
# Means: the picked folder is not one of osu!lazer, so nothing changes; client.realm is the name of a file that lies in the right one
# Room: wraps, about 45 letters a line, 3 lines at most
import-osu-lazer-not-in-folder = That folder has no osu!lazer library. Choose the folder with client.realm.

# Where: warning toast under settings-osu-lazer-library
# Means: the switch or the folder stays as it was, because the game's own data could not be opened or saved: mostly a full disk or one that takes no changes
# Room: wraps, about 45 letters a line, 3 lines at most
import-osu-lazer-unsaved = The change could not be saved. The drive OpenRT saves to may be full or read-only.

# Where: warning toast under settings-osu-lazer-library, once each time the library goes away
# Means: the library was there before and is not now, mostly because its drive is not connected; its songs are not listed until it is back, and nothing is lost
# Room: wraps, about 45 letters a line, 3 lines at most
import-osu-lazer-away = Library not found. Make sure its drive is connected; its songs are hidden until it returns.

# Where: warning toast under settings-group-song-folders
# Means: the system's folder window did not open
# Room: wraps, about 45 letters a line
import-folder-window-failed = The folder picker could not be shown.

# Where: warning toast under import-notice-title or settings-profile-picture, from settings, the skin editor or the rulesets screen
# Means: the system's file window did not open
# Room: wraps, about 45 letters a line
import-file-window-failed = The file picker could not be shown.

## Rulesets

# Where: title bar of the system's file window opened by rulesets-add-file
# Means: what the window is asking for
# Room: about 50 letters, one line
import-ruleset-window-title = Import ruleset

# Where: the file type list of that window
# Means: names the kind of file shown
# Room: about 30 letters, one line
import-ruleset-file-kind = Ruleset files

## Results of dragging files onto the window

# Where: title of the toasts about files being brought in, including from the skin editor
# Means: says what the toast is about
# Room: about 45 letters, one line
import-notice-title = Import

# Where: title of a warning toast
# Means: a file was refused; the body names the file or the kinds of files that work
# Room: about 45 letters, one line
import-failure-title = Not imported

# Where: body of the toast titled import-failure-title, one toast for each of the first three refused files
# Means: which file was refused and why
# Room: wraps, about 45 letters a line
# $file: such as song.osz
# $reason: one of the texts under the heading about reasons, or a message from the operating system
import-failure-line = { $file }: { $reason }

# Where: body of a toast titled import-failure-title
# Means: something dragged in has an ending the game does not read; lists the endings that work, which stay as they are
# Room: wraps, about 45 letters a line
import-file-kind-unsupported = OpenRT imports charts (.rtm, .ortm), skins (.rts, .orts), storyboards (.ortb), and rulesets (.ruleset)

# Where: body of the toast titled import-notice-title, first part of a list joined with commas
# Means: how many charts are new in the game
# Room: wraps, about 45 letters a line
# $count: 1 or more
import-summary-charts-added = { $count ->
    [one] { $count } chart added
   *[other] { $count } charts added
}

# Where: the list described at import-summary-charts-added
# Means: how many charts replaced an older copy
# Room: part of a wrapping line
# $count: 1 or more
import-summary-charts-updated = { $count ->
    [one] { $count } chart updated
   *[other] { $count } charts updated
}

# Where: the list described at import-summary-charts-added
# Means: how many charts were there before, so nothing was copied
# Room: part of a wrapping line
# $count: 1 or more
import-summary-charts-present = { $count ->
    [one] { $count } chart already in the library
   *[other] { $count } charts already in the library
}

# Where: the list described at import-summary-charts-added
# Means: how many skins are new in the game
# Room: part of a wrapping line
# $count: 1 or more
import-summary-skins-added = { $count ->
    [one] { $count } skin added
   *[other] { $count } skins added
}

# Where: the list described at import-summary-charts-added
# Means: how many skins replaced an older copy
# Room: part of a wrapping line
# $count: 1 or more
import-summary-skins-updated = { $count ->
    [one] { $count } skin updated
   *[other] { $count } skins updated
}

# Where: the list described at import-summary-charts-added
# Means: how many skins were there before, so nothing was copied
# Room: part of a wrapping line
# $count: 1 or more
import-summary-skins-present = { $count ->
    [one] { $count } skin already installed
   *[other] { $count } skins already installed
}

# Where: the list described at import-summary-charts-added
# Means: how many storyboards (moving scenery behind a song) are new in the game
# Room: part of a wrapping line
# $count: 1 or more
import-summary-storyboards-added = { $count ->
    [one] { $count } storyboard added
   *[other] { $count } storyboards added
}

# Where: the list described at import-summary-charts-added
# Means: how many storyboards replaced an older copy
# Room: part of a wrapping line
# $count: 1 or more
import-summary-storyboards-updated = { $count ->
    [one] { $count } storyboard updated
   *[other] { $count } storyboards updated
}

# Where: the list described at import-summary-charts-added
# Means: how many storyboards were there before, so nothing was copied
# Room: part of a wrapping line
# $count: 1 or more
import-summary-storyboards-present = { $count ->
    [one] { $count } storyboard already installed
   *[other] { $count } storyboards already installed
}

# Where: the list described at import-summary-charts-added
# Means: how many rulesets (sets of scoring rules) are new in the game
# Room: part of a wrapping line
# $count: 1 or more
import-summary-rulesets-added = { $count ->
    [one] { $count } ruleset added
   *[other] { $count } rulesets added
}

# Where: the list described at import-summary-charts-added
# Means: how many rulesets replaced an older copy
# Room: part of a wrapping line
# $count: 1 or more
import-summary-rulesets-updated = { $count ->
    [one] { $count } ruleset updated
   *[other] { $count } rulesets updated
}

# Where: the list described at import-summary-charts-added
# Means: how many rulesets were there before, so nothing was copied
# Room: part of a wrapping line
# $count: 1 or more
import-summary-rulesets-present = { $count ->
    [one] { $count } ruleset already installed
   *[other] { $count } rulesets already installed
}

# Where: last part of the list described at import-summary-charts-added
# Means: how many of the dragged files were refused
# Room: part of a wrapping line
# $count: 1 or more
import-summary-refused-count = { $count } not imported

## Reasons shown after a file name

# Where: $reason of import-failure-line, sometimes after an error code that the game prints in front
# Means: the file holds more than the game loads, or more than the computer's memory takes
# Room: part of a wrapping line
import-dropped-too-large = too large to import

# Where: $reason of import-failure-line
# Means: the chart package is damaged or holds no chart
# Room: part of a wrapping line
import-dropped-chart-unreadable = not a readable chart package

# Where: $reason of import-failure-line
# Means: the skin file with the .orts ending is damaged or wrong
# Room: part of a wrapping line
# $detail: a technical message in English, often starting with an error code
import-dropped-orts-unreadable = not a readable .orts skin package ({ $detail })

# Where: $reason of import-failure-line
# Means: the skin archive lacks the file skin.json at its top level, often because the files sit inside one more folder
# Room: part of a wrapping line
import-dropped-skin-file-misplaced = skin.json is not at the archive's root

# Where: $reason of import-failure-line
# Means: the skin archive is damaged
# Room: part of a wrapping line
# $detail: a technical message in English from the system
import-dropped-rts-unreadable = not a readable skin archive ({ $detail })

# Where: $reason of import-failure-line
# Means: the storyboard file with the .ortb ending is damaged or wrong
# Room: part of a wrapping line
# $detail: a technical message in English, or import-dropped-storyboard-unexplained
import-dropped-storyboard-unreadable = not a readable .ortb storyboard package ({ $detail })

# Where: $detail of import-dropped-storyboard-unreadable
# Means: the reader gave no reason
# Room: part of a wrapping line
import-dropped-storyboard-unexplained = invalid storyboard package

# Where: $reason of import-failure-line, for a file with the .osz ending (an osu! song package)
# Means: the package cannot be read and there is no more precise reason
# Room: part of a wrapping line
import-dropped-osz-unreadable = not a readable .osz chart archive

# Where: $reason of import-failure-line, for a file with the .osz ending
# Means: turning the package into the game's own format did not work and there is no more precise reason
# Room: part of a wrapping line
import-dropped-osz-unconvertible = failed to convert .osz archive

# Where: $reason of import-failure-line, after an error code that the game prints in front
# Means: the package holds no chart file (ending .osu)
# Room: part of a wrapping line
# $file: the package, such as song.osz
import-dropped-osz-empty = Archive '{ $file }' contains no .osu files.

# Where: $reason of import-failure-line, after an error code that the game prints in front
# Means: the package has charts only for other osu! game types; only osu!mania (type 3 in the file) works
# Room: part of a wrapping line
# $file: the package, such as song.osz
import-dropped-osz-other-modes = Archive '{ $file }' contains no mode-3 charts.

# Where: $reason of import-failure-line, after an error code that the game prints in front
# Means: the music file a chart names is missing from the package
# Room: part of a wrapping line
# $audio: the missing file, such as audio.mp3
import-dropped-osz-audio-missing = Referenced audio entry '{ $audio }' was not found in .osz archive.

# Where: $reason of import-failure-line, after an error code that the game prints in front
# Means: reading the package from disk did not work
# Room: part of a wrapping line
# $detail: a message from the operating system
import-dropped-osz-damaged = Failed to read .osz archive: { $detail }

# Where: $reason of import-failure-line, after an error code that the game prints in front
# Means: writing the converted chart did not work
# Room: part of a wrapping line
# $detail: a message from the operating system
import-dropped-osz-write-failed = Failed to convert .osz archive: { $detail }

# Where: $reason of import-failure-line, for a ruleset file
# Means: there is no such file
# Room: part of a wrapping line
import-dropped-ruleset-missing = ruleset file could not be found

# Where: $reason of import-failure-line, for a ruleset file
# Means: the file is only a link to another file, which is not accepted
# Room: part of a wrapping line
import-dropped-ruleset-link = shortcut or link files cannot be imported

# Where: $reason of import-failure-line, for a ruleset file
# Means: the file's location on disk is not accepted
# Room: part of a wrapping line
import-dropped-ruleset-path = file path is not allowed

# Where: $reason of import-failure-line, for a ruleset file
# Means: the file holds nothing or is over the size limit of 1 MB
# Room: part of a wrapping line
import-dropped-ruleset-size = ruleset file is empty or too large

# Where: $reason of import-failure-line, for a ruleset file
# Means: the file's contents cannot be read
# Room: part of a wrapping line
import-dropped-ruleset-unreadable = not a readable ruleset file

# Where: $reason of import-failure-line, for a ruleset file
# Means: the file can be read, but its hit timing or other values are wrong
# Room: part of a wrapping line
import-dropped-ruleset-values = ruleset has invalid timing windows or settings

# Where: $reason of import-failure-line, for a ruleset file
# Means: writing the file into the game's folder did not work
# Room: part of a wrapping line
import-dropped-ruleset-uncopied = could not copy ruleset file

# Where: $reason of import-failure-line, for a ruleset file
# Means: the file was refused for any other reason
# Room: part of a wrapping line
import-dropped-ruleset-invalid = not a valid ruleset file

# Where: $reason of import-failure-line, for a settings file
# Means: the file is gone by the time the game reads it
# Room: part of a wrapping line
import-dropped-settings-missing = the file does not exist

## Parts of a skin that have no effect

# Where: title of a toast after a skin was brought in
# Means: the skin works, but some of what it contains is ignored; the body lists what
# Room: about 45 letters, one line
import-skin-leftovers-title = Not all of this skin is used

# Where: body of the toast under import-skin-leftovers-title, one sentence among several
# Means: the game ignores these kinds of files in the skin for now
# Room: wraps, about 45 letters a line; the toast stays 9 seconds
# $parts: one, two or three of the next three entries, joined with commas and the word "and"
import-skin-files-unused = OpenRT does not show or play its { $parts } yet.

# Where: inside $parts of import-skin-files-unused
# Means: the skin's own pictures for keys
# Room: part of a wrapping line
import-skin-part-keys = key pictures

# Where: inside $parts of import-skin-files-unused
# Means: the skin's own pictures for the hit grades
# Room: part of a wrapping line
import-skin-part-judgments = judgment pictures

# Where: inside $parts of import-skin-files-unused
# Means: the skin's own audio files
# Room: part of a wrapping line
import-skin-part-audio = sounds

# Where: body of the toast under import-skin-leftovers-title
# Means: the skin sets how a key looks while the mouse pointer is over it, which has no effect
# Room: wraps, about 45 letters a line
import-skin-hover-unused = Colors for a hovered key are not used.

# Where: body of the toast under import-skin-leftovers-title
# Means: the skin sets both a shared key colour and separate ones; the shared one wins
# Room: wraps, about 45 letters a line
import-skin-single-colors-unused = It has one color for all keys, so its colors for single keys are not used.

# Where: body of the toast under import-skin-leftovers-title
# Means: notes pressed at the same moment get their colour, but the extra glow the skin asks for is missing
# Room: wraps, about 45 letters a line
import-skin-chord-glow-unused = Notes hit together have one color, without a separate glow.

# Where: body of the toast under import-skin-leftovers-title
# Means: the skin writes some colours in a form the game does not understand; those appear white
# Room: wraps, about 45 letters a line
import-skin-colors-unreadable = Some of its colors cannot be read and show as white.

# Where: inside import-skin-files-unused, joining the last two entries of the list; earlier ones are joined with commas
# Means: the end of a list such as the one in import-skin-files-unused
# Room: free
# $first: the entries before the last one
# $last: the last entry
import-list-last-pair = { $first } and { $last }

## The report on a settings file, card at the top

# Where: settings page, big line of the card after a Rhythm Typer file was read
# Means: the file was read and handled; counts and a list follow
# Room: about 60 letters, one line
import-settings-read-finished = Import finished

# Where: the same card, marked red, without counts or list
# Means: the picked file is not the kind that Rhythm Typer saves its settings in; the player needs the right file
# Room: about 60 letters, one line, cut off with an ellipsis
import-settings-file-unrecognized = This file is not a Rhythm Typer settings export

# Where: small count labels on the card, each followed by a number, and the tag beside each line of the list
# Means: the value was taken over unchanged
# Room: about 12 letters, one line
import-result-taken = Applied

# Where: the places described at import-result-taken
# Means: the value was taken over in another unit or form
# Room: about 12 letters, one line
import-result-reshaped = Converted

# Where: the places described at import-result-taken
# Means: the setting was left out on purpose; the line says why
# Room: about 12 letters, one line
import-result-skipped = Ignored

# Where: the places described at import-result-taken
# Means: the value in the file is out of range or broken, so the player's own stays
# Room: about 12 letters, one line
import-result-rejected = Invalid

# Where: the places described at import-result-taken
# Means: the setting points to a skin or keyboard layout this computer does not have
# Room: about 12 letters, one line
import-result-absent = Missing

# Where: the places described at import-result-taken
# Means: the value is fine but writing it did not work
# Room: about 12 letters, one line
import-result-unsaved = Failed

## Report list, last column: what happened and why

# Where: last column of the report list, one line per setting
# Means: the web game has removed this setting since the file was saved
# Room: about 100 letters, one line, cut off with an ellipsis
import-detail-setting-removed = Rhythm Typer no longer has this setting

# Where: last column of the report list
# Means: the setting changes nothing in the web game either
# Room: about 100 letters, one line
import-detail-setting-inert = does nothing in Rhythm Typer

# Where: last column of the report list
# Means: the file holds an entry the web game does not know
# Room: about 100 letters, one line
import-detail-setting-unknown = Rhythm Typer has no setting of this name

# Where: last column of the report list
# Means: this game cannot do that so far
# Room: about 100 letters, one line
import-detail-feature-absent = OpenRT has no matching feature yet

# Where: last column of the report list
# Means: the setting only concerns playing on the internet
# Room: about 100 letters, one line
import-detail-internet-only = only matters for online play

# Where: last column of the report list
# Means: the setting only concerns the web game's own site
# Room: about 100 letters, one line
import-detail-website-only = only for the Rhythm Typer website

# Where: last column of the report list
# Means: the setting only concerns the web game's tool for making charts
# Room: about 100 letters, one line
import-detail-editor-only = only for Rhythm Typer's map editor

# Where: last column of the report list
# Means: the value belongs to the web game's self-made skin, which the file does not select
# Room: about 100 letters, one line
import-detail-unused-skin-value = only used by Rhythm Typer's custom skin, which this file does not use

# Where: last column of the report list
# Means: there is only one shipped collection of note sounds here so far
# Room: about 100 letters, one line
import-detail-soundsets-absent = OpenRT has no hitsound sets yet

# Where: last column of the report list
# Means: the beat ticker is not built so far
# Room: about 100 letters, one line
import-detail-ticker-absent = OpenRT has no metronome yet

# Where: last column of the report list
# Means: here note sounds are heard at the key press, not at the note's moment
# Room: about 100 letters, one line
import-detail-press-sounds = OpenRT plays hit sounds when you press

# Where: last column of the report list
# Means: the shared timing corrections are fetched from the web game's own computers, which this game does not use
# Room: about 100 letters, one line
import-detail-shared-delays = shared offsets come from Rhythm Typer's servers

# Where: last column of the report list
# Means: rounded keys cannot have their corner roundness changed here so far
# Room: about 100 letters, one line
import-detail-corners-absent = OpenRT has no corner radius setting for rounded keys

# Where: last column of the report list
# Means: the song list's background picture is not drawn out of focus here so far
# Room: about 100 letters, one line
import-detail-blur-absent = OpenRT does not blur song select backgrounds yet

# Where: last column of the report list
# Means: the thickness of the link between notes cannot be changed
# Room: about 100 letters, one line
import-detail-links-absent = OpenRT has no setting for how thick linked notes are

# Where: last column of the report list
# Means: the spikes of notes to avoid cannot be changed
# Room: about 100 letters, one line
import-detail-spikes-absent = OpenRT has no setting for the spikes of mines

# Where: last column of the report list
# Means: the fading of repeat-hit notes cannot be changed
# Room: about 100 letters, one line
import-detail-bursts-absent = OpenRT has no setting for how burst notes fade

# Where: last column of the report list
# Means: no switch is needed, since this game never narrows the ranges
# Room: about 100 letters, one line
import-detail-ranges-open = OpenRT always allows the wide ranges

# Where: last column of the report list
# Means: playing faster or slower cannot be set in this way so far
# Room: about 100 letters, one line
import-detail-speed-absent = OpenRT has no rate change setting yet

# Where: last column of the report list
# Means: the turned-around modifier is not built so far
# Room: about 100 letters, one line
import-detail-reverse-absent = OpenRT has no reverse mod yet

# Where: last column of the report list
# Means: the chance placement modifier is not built so far
# Room: about 100 letters, one line
import-detail-random-absent = OpenRT has no random placement mod yet

# Where: last column of the report list
# Means: flipping the chart is not available in the typing mode so far
# Room: about 100 letters, one line
import-detail-mirror-absent = OpenRT has no mirror mod for typing yet

# Where: last column of the report list
# Means: menus cannot be made bigger or smaller so far
# Room: about 100 letters, one line
import-detail-scaling-absent = OpenRT has no interface scale setting yet

# Where: last column of the report list
# Means: menus here come only in a light and a dark look, not in a chosen background colour
# Room: about 100 letters, one line
import-detail-light-dark = OpenRT's menus are light or dark instead of a background color

# Where: last column of the report list
# Means: this game's own drawing speed setting stays as the player has it
# Room: about 100 letters, one line; the capitalised words match a setting's name in settings.ftl
import-detail-own-limit = OpenRT keeps its own Frame limit

# Where: last column of the report list
# Means: keys cannot be reassigned in this way so far
# Room: about 100 letters, one line
import-detail-rebinding-absent = OpenRT has no key bindings setting yet

# Where: last column of the report list
# Means: moving pictures behind songs are not supported according to this line
# Room: about 100 letters, one line
import-detail-video-absent = OpenRT has no background video yet

# Where: last column of the report list
# Means: an outdated entry that the web game's self-made skin does not read
# Room: about 100 letters, one line
import-detail-outdated-skin-value = an old setting that Rhythm Typer's custom skin ignores

# Where: last column of the report list
# Means: keys here do not change under the mouse pointer
# Room: about 100 letters, one line
import-detail-pointer-absent = OpenRT keys have no hover look

# Where: last column of the report list
# Means: notes due at the same moment cannot have a light of their own
# Room: about 100 letters, one line
import-detail-chordglow-absent = OpenRT has no separate glow for notes hit together

# Where: last column of the report list
# Means: long-note colours per individual key are not carried over
# Room: about 100 letters, one line
import-detail-perkey-longs = OpenRT does not bring over hold colors for single keys

# Where: last column of the report list
# Means: the entry describes the file itself, such as its date
# Room: about 100 letters, one line
import-detail-file-information = about the file, not a setting

# Where: last column of the report list
# Means: the file stores the value twice, in an old and a new place; the new one counts
# Room: about 100 letters, one line
import-detail-newer-used = the file also has this setting in its newer place, which is used

# Where: last column of the report list
# Means: the unit of the value is the width of one key
# Room: about 100 letters, one line
import-detail-key-units = measured in key widths

# Where: last column of the report list
# Means: the value before and after, without units
# Room: about 100 letters, one line
# $from: such as 0.5
# $to: such as 50
import-detail-percent-change = { $from } -> { $to }%

# Where: last column of the report list
# Means: the value before in seconds and after in milliseconds
# Room: about 100 letters, one line
# $from: the value in the file, such as 0.42
# $to: the value used here, such as 420
import-detail-seconds-change = { $from } s -> { $to } ms

# Where: last column of the report list
# Means: a value in milliseconds was rounded
# Room: about 100 letters, one line
# $from: the value in the file, such as -24.5
# $to: the value used here, such as -25
import-detail-rounded-milliseconds = { $from } ms -> { $to } ms

# Where: last column of the report list
# Means: the file says how much of the background picture shows; this game says how much it is darkened
# Room: about 100 letters, one line
# $visible: such as 80
# $dimmed: such as 20
import-detail-dim-change = { $visible }% visible -> { $dimmed }% dimmed

# Where: last column of the report list
# Means: the file holds the web game's default highlight colour, so the player's choice here is not replaced
# Room: about 100 letters, one line
import-detail-default-highlight = this is the game's standard accent, so your accent color stays

# Where: last column of the report list
# Means: the file's highlight colour now colours the menus and the skins that come with the game
# Room: about 100 letters, one line
# $color: such as #EC4899
import-detail-highlight-taken = { $color } -> your accent color, for the menus and the built-in skins

# Where: last column of the report list
# Means: the file also stores the scheme's colours themselves, which win over its name
# Room: about 100 letters, one line
import-detail-scheme-superseded = the file also has the theme's colors, which are used

# Where: last column of the report list
# Means: the file names a colour scheme that nobody knows
# Room: about 100 letters, one line
import-detail-scheme-unknown = the game has no theme of this name

# Where: last column of the report list
# Means: the file holds the default scheme, so the player's highlight colour is not replaced
# Room: about 100 letters, one line
import-detail-default-scheme = this is the game's standard theme, so your accent color stays

# Where: last column of the report list
# Means: a named scheme was turned into its highlight colour only; scheme backgrounds do not exist here
# Room: about 100 letters, one line
# $scheme: such as sakura
# $color: such as #EC4899
import-detail-scheme-taken = { $scheme } -> your accent color { $color }; OpenRT has no themed backgrounds

# Where: last column of the report list
# Means: the transparency part of the background colour was dropped
# Room: about 100 letters, one line
# $from: such as #11223344
# $to: such as #112233
import-detail-opaque-backdrop = { $from } -> { $to } (the background color cannot be see-through)

# Where: last column of the report list, for a loudness value
# Means: the file's level is so low that the matching level here is silence
# Room: about 100 letters, one line
# $level: such as 0%
# $from: the level in the file, such as 1
import-detail-volume-silent = { $from } -> { $level } (silent: too quiet for OpenRT's volume slider)

# Where: last column of the report list, for a loudness value
# Means: the slider here ends below the file's level, so this game stays somewhat quieter, by the given number of decibels
# Room: about 100 letters, one line
# $level: such as 100%
# $decibels: such as 2.5
# $from: the level in the file, such as 100
import-detail-volume-capped = { $from } -> { $level } (capped at the top of the slider, so OpenRT is { $decibels } dB quieter than Rhythm Typer)

# Where: last column of the report list, for a loudness value
# Means: the number differs, but it sounds as loud as before
# Room: about 100 letters, one line
# $level: such as 85%
# $from: the level in the file, such as 40
import-detail-volume-matched = { $from } -> { $level } (same loudness on OpenRT's volume slider)

# Where: last column of the report list
# Means: the value was below the lower limit here and was raised to it
# Room: about 100 letters, one line
# $from: the value in the file, such as 0.1
# $to: the value used here, such as 0.2
import-detail-raised-minimum = { $from } -> { $to } (the smallest OpenRT allows)

# Where: last column of the report list
# Means: the row shifts need one number per row of letters and the file has something else
# Room: about 100 letters, one line
import-detail-rows-incomplete = needs three numbers, one for each letter row

# Where: last column of the report list
# Means: the value is kept inside the skin
# Room: about 100 letters, one line
import-detail-skin-stored = saved with the skin

# Where: last column of the report list
# Means: the strictness value was outside its range and the nearest limit is used
# Room: about 100 letters, one line
# $from: the value in the file, such as 12
# $min: the lowest allowed number, such as 0
# $max: the highest allowed number, such as 11
# $to: the value used here, such as 11
import-detail-strictness-limited = { $from } is outside { $min } to { $max } -> { $to }

# Where: last column of the report list
# Means: the strictness value (OD) was rounded to the nearest allowed step
# Room: about 100 letters, one line
# $from: the value in the file, such as 7.26
# $to: the value used here, such as 7.3
# $step: such as 0.1
import-detail-strictness-stepped = { $from } -> { $to } (custom OD moves in steps of { $step })

# Where: last column of the report list
# Means: the file assigns no key to the box for typing anything
# Room: about 100 letters, one line
import-detail-typingkey-unset = the game has no free typing key set

# Where: last column of the report list
# Means: the key written in the file is not recognised, so the player's key is not changed
# Room: about 100 letters, one line
# $key: the key as the file names it
import-detail-typingkey-unrecognized = OpenRT cannot tell which key "{ $key }" is, so the free typing key stays as it is

# Where: last column of the report list
# Means: that key already does something during play, so it cannot open the typing box
# Room: about 100 letters, one line
# $key: such as F11
import-detail-typingkey-taken = { $key } is a key the game uses, so the free typing key stays as it is

# Where: last column of the report list
# Means: that key removes characters inside the box, so it cannot open the box
# Room: about 100 letters, one line
# $key: Backspace or Delete
import-detail-typingkey-erasing = { $key } erases text in the free typing box, so the free typing key stays as it is

# Where: last column of the report list
# Means: a player-made letter arrangement is incomplete or repeats letters
# Room: about 100 letters, one line
import-detail-arrangement-unusable = this layout cannot be used: it needs three rows of ten different letters, each with a label

# Where: last column of the report list; may be joined to import-detail-numberrow-dropped with "; "
# Means: keys without any writing were kept as blank
# Room: about 100 letters, one line
# $count: how many keys had no writing
import-detail-blank-labels = { $count } empty labels read as blank keys

# Where: last column of the report list; may follow import-detail-blank-labels
# Means: the arrangement is taken over without its number keys, which keep showing digits
# Room: about 100 letters, one line
import-detail-numberrow-dropped = added without its own number row, so the number keys keep their digits

# Where: last column of the report list
# Means: the installed skin with the same name as in the file is now chosen
# Room: about 100 letters, one line
import-detail-skin-chosen = selects the installed skin of this name

# Where: last column of the report list
# Means: the file should name a skin but does not
# Room: about 100 letters, one line
import-detail-skin-unnamed = the file names no skin

# Where: last column of the report list
# Means: the skin name matters only when the web game used a skin file the player had brought there
# Room: about 100 letters, one line
import-detail-skinname-irrelevant = only used with a skin file you added to Rhythm Typer

# Where: last column of the report list
# Means: the colour entry is not one the web game knows
# Room: about 100 letters, one line
import-detail-color-unknown = Rhythm Typer has no color of this name

# Where: last column of the report list
# Means: a size in pixels was rounded or limited to the range allowed here
# Room: about 100 letters, one line
# $from: the value in the file, such as 500
# $to: the value used here, such as 120
# $min: the lowest allowed number, such as 12
# $max: the highest allowed number, such as 120
import-detail-pixels-limited = { $from } px -> { $to } px (OpenRT keeps whole pixels from { $min } to { $max })

# Where: last column of the report list
# Means: the file holds an untouched default, so this game's own look of the typing box is kept
# Room: about 100 letters, one line
import-detail-default-typebox = Rhythm Typer's standard value, so the typing box keeps following OpenRT's theme

# Where: last column of the report list
# Means: a skin value was moved inside the range allowed here
# Room: about 100 letters, one line
# $from: the value in the file
# $to: the value used here, one of the two limits
# $min: the lowest allowed number, such as 1
# $max: the highest allowed number, such as 20
import-detail-range-limited = { $from } -> { $to } (OpenRT's range is { $min } to { $max })

# Where: last column of the report list
# Means: the file names a colouring method the web game does not know, which it treats as another one
# Room: about 100 letters, one line
# $from: the word found in the file
# $to: the word used instead
import-detail-method-substituted = { $from } -> { $to } (Rhythm Typer counts a mode it does not know as { $to })

# Where: last column of the report list
# Means: the web game colours only the listed note fractions, so this entry has no effect
# Room: about 100 letters, one line
import-detail-fraction-unused = Rhythm Typer only colors 1/1, 1/2, 1/3, 1/4, 1/6, 1/8, 1/12 and 1/16 notes

# Where: last column of the report list
# Means: the beat-colour entry is not one the web game knows
# Room: about 100 letters, one line
import-detail-fraction-unknown = Rhythm Typer has no snap color of this name

# Where: last column of the report list
# Means: two note display styles exclude each other, so one of them was switched off
# Room: about 100 letters, one line
import-detail-styles-exclusive = on -> off (only one of mixed and combined can be on; mixed stays on)

# Where: last column of the report list
# Means: the value holds for this session only, because no skin file is written for it
# Room: about 100 letters, one line
import-detail-session-only = kept on your current skin until the game restarts

# Where: last column of the report list
# Means: the same as import-detail-session-only, after a description of how the value changed
# Room: about 100 letters, one line
# $change: one of the texts that show a value before and after
import-detail-session-after-change = { $change }, kept on your current skin until the game restarts

# Where: last column of the report list
# Means: a placement counted in key widths was turned into pixels
# Room: about 100 letters, one line
# $widths: such as 0.5
# $pixels: such as 40
import-detail-offset-converted = { $widths } key widths -> { $pixels } px

# Where: last column of the report list
# Means: as import-detail-offset-converted, and the result was limited to the allowed range
# Room: about 100 letters, one line
# $widths: such as 4
# $pixels: such as 500
# $min: always -500
# $max: always 500
import-detail-offset-limited = { $widths } key widths -> { $pixels } px (kept within OpenRT's { $min } to { $max } px)

# Where: last column of the report list
# Means: the file picks a letter arrangement it does not contain
# Room: about 100 letters, one line
import-detail-arrangement-absent = the file does not hold this layout, so your layout stays

# Where: last column of the report list
# Means: the file picks a shipped arrangement that this game does not offer
# Room: about 100 letters, one line
import-detail-arrangement-unsupported = OpenRT has only the QWERTY layout and custom layouts, so the layout stays

# Where: last column of the report list
# Means: the web game's self-made skin was rebuilt as a new skin here, which is now chosen
# Room: about 100 letters, one line
# $skin: the name of the new skin
import-detail-skin-rebuilt = custom -> the skin "{ $skin }", written to the skins folder and selected

# Where: last column of the report list
# Means: the web game's default skin does not ship here, so a lookalike was made from its default colours
# Room: about 100 letters, one line
# $skin: the name of the new skin
import-detail-default-skin-rebuilt = default -> the skin "{ $skin }", built from Rhythm Typer's default key colors because OpenRT has no copy of that skin

# Where: last column of the report list
# Means: the number is out of range, so the player's own value is kept
# Room: about 100 letters, one line
# $value: the number found in the file
# $min: the lowest allowed number, such as 0
# $max: the highest allowed number, such as 11
import-detail-out-of-range = { $value } is outside { $min } to { $max }, so your setting stays

# Where: last column of the report list
# Means: the file holds a choice that does not exist
# Room: about 100 letters, one line
# $value: the word found in the file
import-detail-choice-unknown = Rhythm Typer has no choice called { $value }, so your setting stays

# Where: last column of the report list
# Means: the value in the file is broken, so the player's own is kept
# Room: about 100 letters, one line
import-detail-value-damaged = this is damaged in the file, so your setting stays

# Where: last column of the report list
# Means: a colour in the file is broken, so the player's own is kept
# Room: about 100 letters, one line
import-detail-color-damaged = this color is damaged in the file, so your setting stays

# Where: last column of the report list
# Means: the settings file carries no skin files, so the skin in use is not changed
# Room: about 100 letters, one line
import-detail-skinfiles-absent = a settings file does not hold your skin files, so your skin stays

# Where: last column of the report list
# Means: the skin the file names is not installed here, and the file carries no skin files
# Room: about 100 letters, one line, cut off with an ellipsis
# $skin: the skin's name
import-detail-skin-uninstalled = no installed skin is named "{ $skin }"; a settings file does not hold your skin files, so your skin stays

# Where: last column of the report list
# Means: writing the rebuilt skin did not work
# Room: about 100 letters, one line
import-detail-skin-unsaved = The skin could not be saved.
