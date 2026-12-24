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
