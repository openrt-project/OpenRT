## Adding a skin

# Where: top bar button of the skin editor in the falling notes mode
# Means: asks for a skin file and adds it
# Room: about 16 letters in the top bar
skins-add-lane-skin = Import skin

## The skin editor: top bar, buttons and hints

# Where: skin editor, name of the screen in the top bar; the skin's own name follows it
# Means: the screen that changes how a skin looks and sounds
# Room: about 20 letters
skins-editor-title = Skin editor

# Where: skin editor, top bar button in the typing mode
# Means: asks for a skin file and adds it; .rts is a file ending
# Room: about 16 letters
skins-add-typing-skin = Import .rts

# Where: skin editor, highlighted top bar button in the typing mode
# Means: writes the skin as one file to the exports folder; .rts is a file ending
# Room: about 16 letters
skins-save-typing-copy = Export .rts

# Where: skin editor, highlighted top bar button in the falling notes mode
# Means: the same as skins-save-typing-copy with the game's own file ending .orts
# Room: about 16 letters
skins-save-lane-copy = Export .orts

# Where: skin editor, button at the bottom of the list at the left, and title of the dialog it opens
# Means: goes back to an earlier saved state of the skin
# Room: about 30 letters
skins-return-to-backup = Restore a backup

# Where: skin editor, lowest button of the list at the left
# Means: puts every setting of the skin back to how a new skin has it, after a question
# Room: about 30 letters
skins-reset-all-settings = Reset all to defaults

# Where: skin editor, key hint strip, beside Ctrl+Y
# Means: applies again the change that was just taken back
# Room: about 10 letters
skins-repeat-undone-change = Redo

## Pages of the skin editor

# Where: list at the left and heading of the page about how keys look
# Means: shape, colors and size of the keys
# Room: about 28 letters
skins-keys-page = Key settings

# Where: list at the left and heading
# Means: the letters drawn on the keys
# Room: about 28 letters
skins-labels-page = Label settings

# Where: list at the left and heading
# Means: how notes, long notes and hit effects look
# Room: about 28 letters
skins-notes-effects-page = Game elements

# Where: list at the left and heading
# Means: extra colors for notes that arrive together or by their place in the beat
# Room: about 28 letters
skins-note-colouring-page = Extra note coloring

# Where: list at the left and heading
# Means: the box with the text the player types in the typing mode
# Room: about 28 letters
skins-typing-page = Typing

# Where: list at the left and heading
# Means: colors set for single keys on a drawn keyboard
# Room: about 28 letters
skins-key-colours-page = Per-key colors

# Where: list at the left and heading
# Means: the skin's general audio files
# Room: about 28 letters
skins-sounds-page = Sounds

# Where: list at the left and heading
# Means: the audio played when a note is hit, by sound set and kind
# Room: about 28 letters
skins-hitsounds-page = Hitsounds

# Where: list at the left and heading, falling notes mode
# Means: the field the notes travel over and the direction they move
# Room: about 28 letters
skins-playfield-page = Playfield & scroll

# Where: list at the left and heading, falling notes mode
# Means: the color of each lane, including turntable lanes
# Room: about 28 letters
skins-lane-colours-page = Lane & scratch colors

# Where: list at the left and heading, falling notes mode
# Means: how notes and the hit targets at the judgment line look
# Room: about 28 letters
skins-notes-page = Notes & receptors

## Messages of the skin editor

# Where: skin editor, green card above the settings after an export
# Means: the file was written to the exports folder
# Room: about 80 letters, one line, longer text is cut
# $file: a file name such as my-skin.rts
skins-copy-saved = Exported { $file }

# Where: skin editor, red card above the settings after a chosen file turned out unusable
# Means: the chosen file is no usable skin; a usable one holds a file named skin.json
# Room: about 80 letters, one line
skins-load-failed = Failed to load skin. Please make sure it's a valid skin file with skin.json

# Where: skin editor, red card above the settings
# Means: the chosen earlier state could not be read, and the skin stays as it is
# Room: about 80 letters, one line
skins-backup-return-failed = Could not restore that backup

# Where: skin editor, card with a progress bar while a chosen file is being read; today only the design gallery shows it
# Means: the named file is being read
# Room: about 80 letters, one line
# $file: a file name such as my-skin.rts
skins-file-reading = Importing { $file }…

## Questions and dialogs of the skin editor

# Where: title of the dialog after skins-reset-all-settings
# Means: asks whether to put the skin's settings back to how a new skin has them
# Room: about 50 letters, one line
skins-confirm-reset = Reset all to defaults?

# Where: first line of the dialog skins-confirm-reset
# Means: what the reset affects: keys, the letters on them, and notes
# Room: about 80 letters, one line, longer text is cut
skins-confirm-reset-scope = Key, label and note settings go back to their defaults.

# Where: second line of the same dialog
# Means: what was chosen for single keys, and the skin's files, are left alone; Ctrl+Z takes the reset back
# Room: about 80 letters, one line, longer text is cut
skins-confirm-reset-kept = Per-key colors and files stay. Ctrl+Z undoes it.

# Where: button of the same dialog that does it
# Means: carries out the reset
# Room: about 18 letters
skins-reset-skin = Reset

# Where: title of the dialog after skins-use-shared-colours
# Means: asks whether all keys should use one set of colors instead of their own
# Room: about 55 letters, one line
skins-confirm-use-shared-colours = Use custom key colors?

# Where: first line of the dialog skins-confirm-use-shared-colours
# Means: the per-key choices are no longer drawn but are still saved
# Room: about 80 letters, one line, longer text is cut
skins-confirm-shared-effect = Per-key key colors stop showing; they stay in the file.

# Where: title of the dialog after skins-use-own-colours
# Means: asks whether each key should use its own colors
# Room: about 55 letters, one line
skins-confirm-use-own-colours = Use per-key colors?

# Where: first line of the dialog skins-confirm-use-own-colours
# Means: the shared key color is no longer drawn and is taken out of the skin file
# Room: about 80 letters, one line, longer text is cut
skins-confirm-own-effect = The custom key color stops showing and is removed from the file.

# Where: last line of both color dialogs
# Means: Ctrl+Z takes the change back
# Room: about 80 letters, one line
skins-confirm-colours-undoable = Ctrl+Z undoes the switch.

# Where: button of both color dialogs that does it
# Means: changes the way keys get their colors
# Room: about 18 letters
skins-change-key-colouring = Switch

# Where: dialog skins-return-to-backup, when there is nothing to list
# Means: the skin has no earlier saved state
# Room: about 80 letters, one line
skins-backups-empty = No backups yet.

# Where: dialog skins-return-to-backup, line above the list of dates
# Means: asks the player to pick one saved state from the list
# Room: about 80 letters, one line
skins-backup-prompt = Choose the backup to restore.

# Where: button of that dialog that takes the highlighted date
# Means: goes on to the question skins-confirm-return
# Room: about 18 letters
skins-use-backup = Choose

# Where: title of the dialog after a saved state was picked
# Means: asks whether to go back to it
# Room: about 55 letters, one line
skins-confirm-return = Restore this backup?

# Where: first line of the dialog skins-confirm-return
# Means: the skin will be as it was at that moment
# Room: about 80 letters, one line
# $date: date and time such as 2030-01-02 14:05:09
skins-confirm-return-effect = The skin returns to how it was on { $date }.

# Where: second line of the same dialog
# Means: Ctrl+Z takes it back
# Room: about 80 letters, one line
skins-confirm-return-undoable = Ctrl+Z undoes the restore.

# Where: button of the same dialog that does it
# Means: puts the chosen saved state back
# Room: about 18 letters
skins-return-skin = Restore

## The page about how keys look

# Where: page skins-keys-page, color field
# Means: fill color of every key; greyed when keys have their own colors
# Room: about 35 letters
skins-key-colour = Key color

# Where: page skins-keys-page, slider 0 to 100 percent in steps of 10
# Means: how solid the key fill is
# Room: about 35 letters
skins-key-opacity = Key opacity

# Where: page skins-keys-page, color field
# Means: color of the line around each key
# Room: about 35 letters
skins-border-colour = Border color

# Where: page skins-keys-page, slider 0 to 10
# Means: width of the line around each key
# Room: about 35 letters
skins-border-thickness = Border thickness

# Where: page skins-keys-page, color field
# Means: fill color of a key while it is held down
# Room: about 35 letters
skins-pressed-colour = Pressed key color

# Where: page skins-keys-page, slider 0 to 100 percent
# Means: how solid the fill of a held key is
# Room: about 35 letters
skins-pressed-opacity = Pressed key opacity

# Where: page skins-keys-page, value of skins-pressed-opacity at zero
# Means: a held key shows no change of fill
# Room: about 10 letters
skins-pressed-opacity-zero = Disabled

# Where: page skins-keys-page, last line, with a button; the line under the name is one of the two, depending on the skin
# Means: whether all keys share one set of colors (first line) or each key has its own, set on the page skins-key-colours-page (second line)
# Room: name about 35 letters, description about 80
# .description-own
# Where: line under skins-key-look while each key has its own colors
# Means: the colors come from the page skins-key-colours-page
# Room: about 80 letters, one line
# .description-shared
# Where: line under skins-key-look while all keys share one set of colors
# Means: the colors of this page go for every key
# Room: about 80 letters, one line
skins-key-look = Key look
    .description-shared = All keys use the colors on this page.
    .description-own = Each key uses its own colors from the Per-key colors page.

# Where: button of skins-key-look while all keys share colors
# Means: changes to one set of colors for each key, after a question
# Room: about 28 letters
skins-use-own-colours = Use per-key colors

# Where: button of skins-key-look while each key has its own colors
# Means: changes to one set of colors shared by all keys, after a question
# Room: about 28 letters
skins-use-shared-colours = Use custom colors

# Where: line under a greyed setting that needs shared key colors
# Means: this skin colors each key separately; change them on the page skins-key-colours-page
# Room: about 80 letters, one line
skins-own-colours-active = This skin colors keys one by one; set them on the Per-key colors page.

# Where: line under a greyed setting on the page skins-key-colours-page
# Means: this skin uses shared key colors; change them on the page skins-keys-page
# Room: about 80 letters, one line
skins-shared-colours-active = This skin uses one set of key colors; set them on the Key settings page.

# Where: line under a skin-wide color when keys have their own colors
# Means: this value is the fallback for keys left untouched on the page skins-key-colours-page
# Room: about 80 letters, one line
skins-colour-fallback-note = Keys without their own color on the Per-key colors page use this.

# Where: line under a skin setting that also exists on the Settings panel
# Means: while this skin is in use, its value wins over the player's own
# Room: about 70 letters, one line
# $setting: the name of the matching switch or list on the Settings panel, taken from the settings file
skins-setting-overridden = Replaces your { $setting } setting while this skin is active.

# Where: line under skins-together-note-colour and skins-together-note-opacity
# Means: while this skin is in use, its color wins over the player's color for notes that arrive together; the name inside has to match that setting in the settings file
# Room: about 80 letters, one line
skins-together-colour-overridden = Replaces your Simultaneous notes color while this skin is active.

# Where: line under a typing box setting the skin does not set yet
# Means: the value comes from the light or dark menu look until the player changes it here
# Room: about 80 letters, one line
skins-theme-followed = Follows the interface theme until you change it.

## Letters on keys, notes and long notes

# Where: page skins-labels-page, switch
# Means: whether letters are drawn on the keys
# Room: about 35 letters
skins-labels-visible = Show labels

# Where: page skins-labels-page, color field
# Means: color of the letters on the keys
# Room: about 35 letters
skins-label-colour = Label color

# Where: page skins-notes-effects-page, slider 1 to 20
# Means: line width of the closing ring and of long note outlines
# Room: about 35 letters
skins-note-thickness = Note thickness

# Where: page skins-notes-effects-page, color field
# Means: color of the ring that shrinks toward a key to show when to press
# Room: about 35 letters
skins-timing-ring-colour = Approach circle color

# Where: page skins-notes-effects-page, color field
# Means: fill color of a long note that is not held yet
# Room: about 35 letters
skins-hold-fill = Hold note fill

# Where: page skins-notes-effects-page, color field
# Means: color of a long note while it is being held
# Room: about 35 letters
skins-hold-active = Hold note active

# Where: page skins-notes-effects-page, slider 0 to 100 percent
# Means: how solid the fill of long notes is
# Room: about 35 letters
skins-hold-opacity = Hold fill opacity

## Colors by timing and place in the beat

# Where: page skins-note-colouring-page, switch
# Means: notes that are due at the same moment get a color of their own
# Room: about 35 letters
skins-together-notes-switch = Show simultaneous notes

# Where: page skins-note-colouring-page, color field
# Means: the color those notes get
# Room: about 35 letters
skins-together-note-colour = Simultaneous notes color

# Where: page skins-note-colouring-page, slider 0 to 100 percent
# Means: how solid that color is
# Room: about 35 letters
skins-together-note-opacity = Simultaneous note opacity

# Where: page skins-note-colouring-page, switch
# Means: notes are colored by where they fall within the beat
# Room: about 35 letters
skins-beat-colouring-switch = Enable snap coloring

# Where: page skins-note-colouring-page, list; its choices are common-beat-rounding-closest, common-beat-rounding-following and common-beat-rounding-song-grid
# Means: how the beat position of a note is found
# Room: about 35 letters
skins-beat-rounding = Snap mode

# Where: page skins-note-colouring-page, row of color squares labelled 1/1, 1/2 and so on
# Means: one color for each way a beat is divided
# Room: about 30 letters, the squares take the rest
skins-beat-colour-list = Snap colors

# Where: page skins-note-colouring-page, switch
# Means: the rings of long notes are colored by beat position too
# Room: about 35 letters
skins-hold-beat-colouring = Enable hold note snap coloring

## The box with the text to type

# Where: page skins-typing-page, slider 12 to 120 pixels
# Means: size of the text to be typed
# Room: about 35 letters
skins-typing-text-size = Typing text size

# Where: page skins-typing-page, color field
# Means: background color of the box that holds the text to type
# Room: about 35 letters
skins-typing-box-colour = Typing box color

# Where: page skins-typing-page, color field
# Means: color of the line around that box
# Room: about 35 letters
skins-typing-border-colour = Typing border color

# Where: page skins-typing-page, slider 0 to 100 pixels
# Means: space between the text and the edge of the box
# Room: about 35 letters
skins-typing-padding = Typing padding

# Where: page skins-typing-page, color field
# Means: color of letters already typed correctly
# Room: about 35 letters
skins-typed-colour = Typed character color

# Where: page skins-typing-page, color field
# Means: color of letters typed incorrectly
# Room: about 35 letters
skins-mistyped-colour = Wrong character color

# Where: page skins-typing-page, color field
# Means: color of the letter to type now
# Room: about 35 letters
skins-current-letter-colour = Current character color

# Where: page skins-typing-page, color field
# Means: color of letters still to come
# Room: about 35 letters
skins-pending-colour = Untyped character color

# Where: page skins-typing-page, color field
# Means: color of the light around the letter to type now
# Room: about 35 letters
skins-current-letter-light = Current character glow

# Where: page skins-typing-page, color field
# Means: color of the bar that shows the time left
# Room: about 35 letters
skins-timebar-colour = Typing time bar color

# Where: page skins-typing-page, color field
# Means: color of the empty part behind that bar
# Room: about 35 letters
skins-timebar-track-colour = Typing time bar track

## The page for single keys

# Where: page skins-key-colours-page, label left of the three choices at the top
# Means: says that the choices decide how many keys a change reaches
# Room: about 20 letters
skins-change-reach = Select

# Where: page skins-key-colours-page, legend with a small dot, left of skins-change-reach
# Means: a dot on a key of the drawn keyboard marks a key with colors of its own
# Room: about 20 letters
skins-own-colour-legend = Own color

# Where: first of the three choices at the top of the page
# Means: a change reaches only the chosen key
# Room: about 8 letters
skins-reach-single = Key

# Where: second choice
# Means: a change reaches the whole keyboard row of the chosen key
# Room: about 8 letters
skins-reach-row = Row

# Where: third choice
# Means: a change reaches every key
# Room: about 8 letters
skins-reach-everything = All

# Where: page skins-key-colours-page, color field
# Means: fill color of the chosen key while it is not held
# Room: about 35 letters
skins-own-key-fill = Key

# Where: same page, color field
# Means: fill color of the chosen key while held
# Room: about 35 letters
skins-own-pressed-fill = Pressed key

# Where: same page, color field
# Means: color of the line around the chosen key
# Room: about 35 letters
skins-own-outline = Border

# Where: same page, color field
# Means: color of the letter on the chosen key
# Room: about 35 letters
skins-own-letter = Label

# Where: same page, color field
# Means: color of the ring that shrinks toward the chosen key
# Room: about 35 letters
skins-own-timing-ring = Approach ring

# Where: same page, color field
# Means: color of long notes on the chosen key before they are held
# Room: about 35 letters
skins-own-hold-note = Hold note

# Where: same page, color field
# Means: color of long notes on the chosen key while held
# Room: about 35 letters
skins-own-held-note = Hold note (held)

## Drawn examples beside the settings

# Where: drawn example beside the settings, caption under the first drawn key
# Means: how a key looks while nothing touches it
# Room: about 18 letters
skins-preview-resting = Key

# Where: drawn example, caption under the second drawn key
# Means: how a key looks while held down
# Room: about 18 letters
skins-preview-held = Pressed

## Picture and sound lines

# Where: value of a picture or sound line, and first choice of its list
# Means: the skin brings no file, so the game's own is used
# Room: about 26 letters
skins-file-built-in = Default

# Where: skin editor, second choice in the list of a picture or sound line
# Means: opens the system's file window to put the player's own file into the skin
# Room: about 26 letters
skins-choose-file = Choose file…

# Where: label left of the number field of a timing picture that has a file
# Means: how big the picture is drawn, 0.1 to 3 times its size
# Room: about 8 letters
skins-picture-size = Scale

# Where: timing pictures page (common-judgments-heading), name of a line; the game shows the word the skin file uses
# Means: the picture for the best hit of the typing mode
# Room: about 30 letters
skins-picture-best-hit = perfect

# Where: same page
# Means: the picture for the second best hit
# Room: about 30 letters
skins-picture-middle-hit = good

# Where: same page
# Means: the picture for the weakest hit
# Room: about 30 letters
skins-picture-weak-hit = ok

# Where: same page
# Means: the picture for a note that was not hit
# Room: about 30 letters
skins-picture-note-missed = miss

# Where: same page
# Means: the picture for a catch note that got away
# Room: about 30 letters
skins-picture-catch-failed = catch_miss

# Where: same page
# Means: the picture for a catch note that was taken
# Room: about 30 letters
skins-picture-catch-success = caught

# Where: page skins-sounds-page, name of a line; the game shows the word the skin file uses
# Means: the sound of hitting a note
# Room: about 30 letters
skins-sound-note-hit = hitsound

# Where: same page
# Means: the sound of each letter typed
# Room: about 30 letters
skins-sound-letter-typed = typesound

# Where: same page
# Means: the sound of a correct letter
# Room: about 30 letters
skins-sound-letter-right = correctsound

# Where: same page
# Means: the sound when the combo is lost
# Room: about 30 letters
skins-sound-combo-lost = combobreak

# Where: same page
# Means: the cheering sound of a good result; the game does not play it yet
# Room: about 30 letters
skins-sound-song-cleared = applause

# Where: same page
# Means: the sound of a failed song; the game does not play it on its own yet
# Room: about 30 letters
skins-sound-song-failed = failsound

# Where: same page
# Means: the sound of menu buttons
# Room: about 30 letters
skins-sound-menu-button = buttonsound

# Where: page skins-hitsounds-page, heading of the first column
# Means: the first of three sound sets that charts can ask for
# Room: about 30 letters
skins-hitsound-set-first = normal

# Where: same page, heading of the second column
# Means: the set with quieter sounds
# Room: about 30 letters
skins-hitsound-set-second = soft

# Where: same page, heading of the third column
# Means: the set with drum sounds
# Room: about 30 letters
skins-hitsound-set-third = drum

# Where: same page, name of the first line of the table
# Means: the basic sound of a hit
# Room: about 18 letters
skins-hitsound-basic = hitnormal

# Where: same page, name of a line
# Means: the extra clapping sound some notes add
# Room: about 18 letters
skins-hitsound-clap = hitclap

# Where: same page, name of a line
# Means: the extra whistling sound some notes add
# Room: about 18 letters
skins-hitsound-whistle = hitwhistle

# Where: same page, name of a line
# Means: the extra crashing sound some notes add
# Room: about 18 letters
skins-hitsound-crash = hitfinish

# Where: same page, name of the last line
# Means: the sound heard while a long note slides
# Room: about 18 letters
skins-hitsound-long-note = sliderslide

## Falling notes: field and scroll

# Where: page skins-playfield-page, list with the choices common-scroll-down and common-scroll-up
# Means: whether notes go up or down the screen
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-scroll-direction
# Means: says which way the notes go toward the hit targets
# Room: about 80 letters, one line
skins-scroll-direction = Scroll direction
    .description = Default direction notes travel toward the receptors.

# Where: same page, slider 5 to 95 percent
# Means: how far along the field the judgment line sits
# Room: about 35 letters
# .description
# Where: line under skins-hit-line-position
# Means: the setting settings-hit-line-position, and a keymode's own, take the place of this value
# Room: about 80 letters
skins-hit-line-position = Receptor position
    .description = Used while Receptor position in Settings is at 85% and the keymode has none of its own.

# Where: same page, slider 20 to 300
# Means: how wide each lane is
# Room: about 35 letters
skins-lane-width = Lane width

# Where: same page, slider 0 to 64
# Means: gap between lanes
# Room: about 35 letters
skins-lane-spacing = Lane spacing

# Where: same page, slider 1 to 2.5 times
# Means: how much wider a turntable lane is than the others
# Room: about 35 letters
skins-scratch-width = Scratch lane width

# Where: same page, color field
# Means: fill color behind the notes of a lane
# Room: about 35 letters
skins-lane-background = Lane background

# Where: same page, slider 0 to 100 percent
# Means: how solid that fill is
# Room: about 35 letters
skins-lane-background-opacity = Lane background opacity

# Where: same page, color field
# Means: color of the lines between lanes
# Room: about 35 letters
skins-divider-colour = Lane divider color

# Where: same page, slider 0 to 10
# Means: width of the lines between lanes
# Room: about 35 letters
skins-divider-width = Lane divider width

## Falling notes: the color of each lane

# Where: page skins-lane-colours-page, label left of the lane layout chips at the top
# Means: the chips choose which number of lanes is shown and edited
# Room: about 14 letters
skins-keymode-chooser = Layout

# Where: same page, color field; the line under it names the lane being edited, one of the two below
# Means: color of the lane picked in the drawing
# Room: name about 35 letters, description about 80
# .description-lane
# Where: line under skins-lane-colour while a normal lane is picked
# Means: names the lane being edited and its layout
# Room: about 80 letters, one line
# $number: position of the lane counted without turntable lanes, such as 3
# $keymode: common-mode-keys or common-mode-keys-scratch
# .description-scratch
# Where: line under skins-lane-colour while a turntable lane is picked
# Means: says that the turntable lane of the layout is being edited
# Room: about 80 letters, one line
# $keymode: common-mode-keys or common-mode-keys-scratch
skins-lane-colour = Selected lane color
    .description-lane = Editing lane { $number } in { $keymode }.
    .description-scratch = Editing scratch lane in { $keymode }.

# Where: same page, color field
# Means: color that marks every turntable lane
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-scratch-colour
# Means: says that the color marks turntable lanes
# Room: about 80 letters, one line
skins-scratch-colour = Scratch lane color
    .description = Color used for scratch lanes.

# Where: same page, last line with a button
# Means: the set of lane colors of the shown layout
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-lane-colour-set
# Means: says that the button brings back the lane colors of the shown layout
# Room: about 80 letters, one line
# $keymode: common-mode-keys or common-mode-keys-scratch
skins-lane-colour-set = Lane palette
    .description = Restore the default colors for { $keymode }.

# Where: page skins-notes-page, list; its choices are skins-mania-note-colours-followed, common-note-colours-by-lane and common-note-colours-by-beat
# Means: what the colors of this skin's Mania notes show
# Room: about 35 letters, one line
skins-mania-note-colours = Note colors

# Where: first choice of skins-mania-note-colours
# Means: the skin chooses nothing, so settings-mania-note-colours decides
# Room: about 20 letters, one line (dropdown list and closed box)
skins-mania-note-colours-followed = Use player setting

# Where: page skins-notes-page, row of color squares labelled 1/1, 1/2 and so on
# Means: the color of a note for each way a beat is divided, used when the notes are colored by beat
# Room: about 30 letters, the squares take the rest
skins-mania-beat-colour-list = Beat colors

# Where: page skins-lane-colours-page, list below the lane colors
# Means: which set of colors the nine lanes of the 9K layout have
# Room: name about 35 letters
# .description
# Where: line under skins-nine-key-colours
# Means: says that the list sets the colors of the nine lanes
# Room: about 80 letters, one line
skins-nine-key-colours = 9K lane colors
    .description = Color pattern for the nine lanes.

# Where: line under skins-nine-key-colours while another layout is shown
# Means: says that the list works once 9K is chosen at the top of the page
# Room: about 80 letters, one line
skins-nine-key-colours-unavailable = Select 9K under Layout above to change this.

# Where: choice of skins-nine-key-colours
# Means: white, yellow, green, blue and red lanes, as PMS players know them
# Room: about 28 letters
skins-nine-key-colours-pms = PMS

# Where: choice of skins-nine-key-colours
# Means: lanes that are white and cyan in turns
# Room: about 28 letters
skins-nine-key-colours-alternating = White and cyan

# Where: closed box of skins-nine-key-colours while the lanes match neither choice
# Means: the skin has colors of its own
# Room: about 28 letters
skins-nine-key-colours-own = Custom

# Where: button of skins-lane-colour-set
# Means: puts the shown layout's lane colors back to how a new skin has them
# Room: about 28 letters
skins-reset-lane-colours = Reset colors

# Where: inside the lane drawing and drawn lane example, on the turntable lane
# Means: very short mark for a turntable lane
# Room: 1 or 2 letters
skins-scratch-mark = S

# Where: same place when a layout has more than one turntable lane
# Means: the mark with the lane's number
# Room: 2 or 3 letters
# $number: 1 or 2
skins-scratch-mark-numbered = S{ $number }

## Falling notes: shapes and hit targets

# Where: page skins-notes-page, list; its choices are the four entries below
# Means: the outline of the falling notes
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-note-shape
# Means: says that the list sets the outline of the notes
# Room: about 80 letters, one line
skins-note-shape = Note shape
    .description = Shape drawn for notes in each lane.

# Where: choice of skins-note-shape
# Means: a flat wide block
# Room: about 28 letters
skins-note-shape-bar = Bar

# Where: choice of skins-note-shape
# Means: a round note
# Room: about 28 letters
skins-note-shape-circle = Circle

# Where: choice of skins-note-shape
# Means: a pointed note showing a direction
# Room: about 28 letters
skins-note-shape-arrow = Arrow

# Where: choice of skins-note-shape
# Means: a square standing on a corner
# Room: about 28 letters
skins-note-shape-diamond = Diamond

# Where: same page, slider 8 to 120
# Means: how tall a note is
# Room: about 35 letters
skins-note-height = Note height

# Where: same page, color field
# Means: color of a hit target while its key is not held
# Room: about 35 letters
skins-hit-target-colour = Receptor color

# Where: same page, color field
# Means: color of a hit target while its key is held
# Room: about 35 letters
skins-held-target-colour = Pressed receptor color

# Where: same page, color field; the line under it shows while no own color is set
# Means: color of the long part of a long note
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-hold-body-colour while the skin sets none
# Means: each note's own color is used until one is chosen
# Room: about 80 letters, one line
skins-hold-body-colour = Hold body color
    .description = Matches each note's color until you change it.

# Where: same page, color field; the line under it shows while no own color is set
# Means: color of the end piece of a long note
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-hold-tail-colour while the skin sets none
# Means: the color of skins-hold-body-colour is used until one is chosen
# Room: about 80 letters, one line
skins-hold-tail-colour = Hold tail color
    .description = Matches the hold body until you change it.

# Where: same page, color field
# Means: color of the notes that must not be hit
# Room: about 35 letters
skins-mine-colour = Mine color

# Where: same page, switch
# Means: lights the target at the judgment line after a successful press
# Room: name about 35 letters, description about 80
# .description
# Where: line under skins-target-flash
# Means: says when the hit target lights up
# Room: about 80 letters, one line
skins-target-flash = Hit lighting
    .description = Flash the receptor when a note is hit.

# Where: same page, slider 0 to 200 percent
# Means: how strong that light is
# Room: about 35 letters
skins-target-flash-strength = Hit lighting strength

## Skins that come with the game

# Where: skin lists on the Settings panel and the skin editor's top bar
# Means: the name of the second shipped skin of the typing mode; only shown, so it may be translated
# Room: about 26 letters
skins-shipped-name-second = Classic

# Where: skin list of the falling notes mode
# Means: the shipped skin of that mode; contains the game's name; only shown
# Room: about 26 letters
skins-shipped-name-lanes = OpenRT VSRG

# Where: skin lists and the skin editor's top bar
# Means: the skin the editor makes when it is opened on a shipped one in the typing mode; only shown, its folder keeps a fixed name
# Room: about 26 letters
skins-own-name-typing = Custom skin

# Where: the same places, falling notes mode
# Means: the skin the editor makes for the falling notes mode; only shown, its folder keeps a fixed name
# Room: about 26 letters
skins-own-name-lanes = Custom VSRG skin
