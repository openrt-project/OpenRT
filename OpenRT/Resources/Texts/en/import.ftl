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
import-picture-window-title = Choose profile picture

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

# Where: toast under settings-group-song-folders
# Means: the folder is no longer connected; its files are untouched
# Room: wraps, about 45 letters a line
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
