# OpenRT, Settings panel and page.
# Search words (.search) are single words separated here by commas; they are never shown.

## Sections: the list at the left, the title above the rows, and the line under the title (full page only)

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about how the menus and the picture behind them look
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-menu-look
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-menu-look = Appearance
    .description = Menu theme, colors, and song background.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about skins and the look of keys
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-skin
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-skin = Skin
    .description = Key shapes and the skin you play with.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section for the modes where notes move down lanes (mode name: common-lane-mode). Listed only for those modes.
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-lane-modes
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-lane-modes = Mania
    .description = Scroll speed, lane layout and per-keymode overrides.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section where the player chooses which keyboard key plays each lane
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-lane-keys
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-lane-keys = Keybinds
    .description = Lane keys for each Mania keymode.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about the on-screen keyboard of the typing mode
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-typing-keyboard
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-typing-keyboard = Keyboard
    .description = Key layout, size, position, and opacity.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about what happens during a song
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-during-play
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-during-play = Gameplay
    .description = How notes approach, fade and react.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about colouring notes by where they fall in the musical beat
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-note-colours
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-note-colours = Note coloring
    .description = Colors that show each note's beat.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section with volume sliders and playback pitch
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-sound
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-sound = Audio
    .description = Volume levels and pitch at different speeds.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about timing corrections, waiting times and how strictly hits are judged
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-timing
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-timing = Timing
    .description = Offsets, delays and judging.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section about the game window and how often it is redrawn
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-screen
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-screen = Display
    .description = Window and frame rate.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section that chooses which system of difficulty and score numbers is shown
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-difficulty-numbers
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-difficulty-numbers = Ratings
    .description = Choose between OpenRT and Rhythm Typer ratings.

# Where: Settings (side panel and full page): the section list at the left and the title over the rows
# Means: the section that reads a settings file of the other game Rhythm Typer and connects song folders; sidebar-add-files leads here
# Room: name about 13 letters, one line, cut off beyond; description about 110 letters, one line (full page only)
# .description
# Where: Settings full page, the line under the title settings-section-bring-over
# Means: says what the section is for
# Room: about 110 letters, one line
settings-section-bring-over = Import
    .description = Import Rhythm Typer settings and add song folders.

## Group headings inside a section

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the player's rating and profile count each lane layout on its own, not all with as many lanes together
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-split-ratings
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-split-ratings, single words separated by commas
# Room: 6 words at most
settings-split-ratings = Separate ratings per layout
    .description = Track ratings separately per layout instead of combining layouts with the same key count.
    .search = layout, rating, profile, split, separate, lanes

# Where: Settings, section settings-section-lane-modes, a small heading over a group of rows
# Means: heads the settings that apply to every key count
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-lane-defaults = Defaults

# Where: Settings, section settings-section-lane-modes, a small heading over a group of rows
# Means: heads the settings that replace the general ones for one key count only (4K, 7K and so on)
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-per-keymode = Per-keymode overrides

# Where: Settings, section settings-section-lane-keys, a small heading over a group of rows
# Means: heads the rows that assign a keyboard key to each lane
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-lane-keys = Lane bindings

# Where: Settings, section settings-section-during-play, a small heading over a group of rows
# Means: heads the settings about how a coming note announces itself before it must be hit
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-incoming-notes = Approach

# Where: Settings, section settings-section-during-play, a small heading over a group of rows
# Means: heads the settings about notes appearing and disappearing
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-notes = Notes

# Where: Settings, section settings-section-during-play, a small heading over a group of rows
# Means: heads the settings about what the screen does when the player presses or hits
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-hit-response = Feedback

# Where: Settings, section settings-section-during-play, a small heading over a group of rows
# Means: heads the settings about the parts of a song where the player types running text (not the mode name)
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-typing-parts = Typing

# Where: Settings, section settings-section-during-play, a small heading over a group of rows
# Means: heads the setting about the animated visuals some songs carry
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-storyboards = Storyboards

# Where: Settings, section settings-section-during-play, a small heading over a group of rows
# Means: heads the player name, avatar and score display settings
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-player = Profile & scores

# Where: Settings, section settings-section-timing, a small heading over a group of rows
# Means: heads the button that opens the rulesets (sets of timing and accuracy rules)
# Room: about 50 letters, one line; some looks show it in capitals
settings-group-rulesets = Rulesets

# Where: Settings, section settings-section-bring-over, small heading; also the title of the toasts about song folders
# Means: the folders elsewhere on the computer that the game reads songs from
# Room: about 45 letters, one line
settings-group-song-folders = Song folders

## Menu look

# Where: Settings, section settings-section-menu-look, one setting row
# Means: chooses bright or dark menu colours .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-menu-theme
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-menu-theme, single words separated by commas
# Room: 6 words at most
settings-menu-theme = Menu theme
    .description = Light or dark menus.
    .search = dark, light, mode, night

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-menu-theme
# Means: bright menu colours
# Room: about 20 letters, one line (dropdown list and closed box)
settings-menu-theme-light = Light

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-menu-theme
# Means: dark menu colours
# Room: about 20 letters, one line (dropdown list and closed box)
settings-menu-theme-dark = Dark

# Where: Settings, section settings-section-menu-look, one setting row
# Means: the one colour used to mark chosen and important things in menus and in the skins that come with OpenRT .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-highlight-colour
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-highlight-colour, single words separated by commas
# Room: 6 words at most
settings-highlight-colour = Accent color
    .description = Highlight color for menus and built-in skins.
    .search = accent, colour, highlight, purple, theme

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: a ready colour
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-purple = Purple

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: a ready colour
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-blue = Blue

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: a ready colour, blue-green
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-teal = Teal

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: a ready colour
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-orange = Orange

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: a ready colour, pinkish purple
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-magenta = Magenta

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: the player picks any colour; a colour row (settings-own-highlight-colour) appears below
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-own = Custom

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-highlight-colour
# Means: shown in the closed box when nothing is picked yet and the menu look supplies its own colour
# Room: about 20 letters, one line (dropdown list and closed box)
settings-highlight-colour-skin = Skin color

# Where: Settings, section settings-section-menu-look, small remark under the colour row in use
# Means: a warning that the chosen colour is easy to confuse with the colour of a poor hit result
# Room: about 40 letters, one line
# $judgment: the name of one of the two worst hit results: common-fifth-tier or common-sixth-tier
settings-highlight-like-judgment = Very close to the { $judgment } color.

# Where: Settings, section settings-section-menu-look, one setting row
# Means: the colour the player chose; listed only while settings-highlight-colour-own is selected .search holds words that find this setting in the search box.
# Room: name about 45 letters, one line; description about 55 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-own-highlight-colour
# Means: says what the setting does
# Room: about 55 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-own-highlight-colour, single words separated by commas
# Room: 6 words at most
settings-own-highlight-colour = Custom accent color
    .description = Custom color used for highlights.
    .search = accent, colour, highlight, custom, hex

# Where: Settings, section settings-section-menu-look, one setting row
# Means: chooses the whole visual style of the menus (not of the notes) .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-menu-skin
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-menu-skin, single words separated by commas
# Room: 6 words at most
settings-menu-skin = UI skin
    .description = Menu style, fonts, and layout.
    .search = interface, theme

# Where: Settings, section settings-section-menu-look, one setting row
# Means: how much the picture behind a song is darkened while playing .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-play-background-darkening
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-play-background-darkening, single words separated by commas
# Room: 6 words at most
settings-play-background-darkening = Background dim
    .description = Darkens the song background during play.
    .search = brightness, darken, bg, wallpaper

# Where: Settings, section settings-section-menu-look, one setting row
# Means: how much the song picture is darkened on the screen where songs are picked .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-select-background-darkening
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-select-background-darkening, single words separated by commas
# Room: 6 words at most
settings-select-background-darkening = Song select dim
    .description = Darkens the song background on song select.
    .search = dim, darken, wallpaper, menu, select, brightness

# Where: Settings, section settings-section-menu-look, one setting row
# Means: the solid colour that shows behind the song picture. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 45 letters, one line; description about 55 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-backdrop-colour
# Means: says what the setting does
# Room: about 55 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-backdrop-colour, single words separated by commas
# Room: 6 words at most
settings-backdrop-colour = Background color
    .description = Solid color shown behind the song background.
    .search = colour, black, backdrop, wallpaper, solid, fill

# Where: Settings, section settings-section-menu-look, one setting row
# Means: how the column of buttons at the left edge of the song picking screen looks .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-side-menu
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-side-menu, single words separated by commas
# Room: 6 words at most
settings-side-menu = Menu rail
    .description = Navigation bar on the left of song select.
    .search = sidebar, navigation, icons, labels, tooltip

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-side-menu
# Means: each button shows a picture and its name
# Room: about 20 letters, one line (dropdown list and closed box)
settings-side-menu-named = Icons and labels

# Where: Settings, section settings-section-menu-look, a choice in the list of settings-side-menu
# Means: each button shows a picture without its name
# Room: about 20 letters, one line (dropdown list and closed box)
settings-side-menu-pictures = Icons only

# Where: Settings, section settings-section-menu-look, one setting row, a switch
# Means: whether the game asks on the internet for a newer version and says when one is out .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-new-version-notice
# Means: says what the setting does: once a day the game asks GitHub, where its releases are
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-new-version-notice, single words separated by commas
# Room: 6 words at most
settings-new-version-notice = Check for updates
    .description = Checks GitHub daily for new releases (sends only your app version).
    .search = update, updates, upgrade, release, version, github

## Skin

# Where: Settings, section settings-section-skin, one setting row
# Means: which skin is in use in the typing mode .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-typing-skin
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-typing-skin, single words separated by commas
# Room: 6 words at most
settings-typing-skin = Active skin
    .description = The skin that colors keys, notes and judgments.
    .search = preset, current, switch

# Where: Settings, section settings-section-skin, one setting row
# Means: the shape of the on-screen keys. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-key-shape
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-key-shape, single words separated by commas
# Room: 6 words at most
settings-key-shape = Key shape
    .description = The outline of every key.
    .search = circle, square, hexagon, diamond, triangle, round

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: round
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-circle = Circle

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: four sides with soft corners
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-rounded-square = Rounded square

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: heart outline
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-heart = Heart

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: star outline
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-star = Star

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: six sides
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-hexagon = Hexagon

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: square standing on a corner
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-diamond = Diamond

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: three sides, point up
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-triangle = Triangle

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: three sides, point down
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-flipped-triangle = Inverted triangle

# Where: Settings, section settings-section-skin, a choice in the list of settings-key-shape
# Means: a key shape: four sides with sharp corners
# Room: about 20 letters, one line (dropdown list and closed box)
settings-key-shape-square = Square

# Where: Settings, section settings-section-skin, one setting row
# Means: which skin is in use in the lane modes; the targets sit at the hit line .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-lane-skin
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-lane-skin, single words separated by commas
# Room: 6 words at most
settings-lane-skin = Mania skin
    .description = The skin used for Mania lanes, notes and receptors.
    .search = mania, vsrg, skin, preset, lanes, receptors

# Where: Settings, section settings-section-skin, one setting row
# Means: the row that leads to the skin editor .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-skin-editor
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-skin-editor, single words separated by commas
# Room: 6 words at most
settings-skin-editor = Edit skin
    .description = Open the skin editor for the active skin.
    .search = editor, customize, create

# Where: Settings, section settings-section-skin, the button on the row settings-skin-editor
# Means: opens the skin editor
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-open-skin-editor = Edit skin…

# Where: Settings, section settings-section-skin, one setting row
# Means: the row for adding a skin from a file. .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-skin-file
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-skin-file, single words separated by commas
# Room: 6 words at most
settings-skin-file = Import skin
    .description = Import a skin from an .orts, .rts, or .zip file.
    .search = load, install, open

# Where: Settings, section settings-section-skin, the button on the row settings-skin-file
# Means: opens a file window to import a skin
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-add-skin-file = Import skin…

## On-screen keyboard (typing mode)

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: which character labels appear on the virtual keyboard (keyboard layout). The other choices are layouts the player made, shown by their names. .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keyboard-layout
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keyboard-layout, single words separated by commas
# Room: 6 words at most
settings-keyboard-layout = Layout
    .description = Which character labels are shown on the virtual keyboard.
    .search = qwerty, azerty, dvorak, colemak, keymap

# Where: Settings, section settings-section-typing-keyboard, a choice in the list of settings-keyboard-layout
# Means: the layout that comes with the game: its standard name and country
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keyboard-layout-qwerty = QWERTY (US)

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: how large the keys are. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-key-size
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-key-size, single words separated by commas
# Room: 6 words at most
settings-key-size = Key size
    .description = Size of each key.
    .search = scale, bigger, smaller, zoom

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: the distance between neighbouring keys side by side. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-key-spacing
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-key-spacing, single words separated by commas
# Room: 6 words at most
settings-key-spacing = Key spacing
    .description = Gap between keys in a row.
    .search = distance, padding, horizontal

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: the distance between the three rows of keys. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-row-spacing
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-row-spacing, single words separated by commas
# Room: 6 words at most
settings-row-spacing = Row spacing
    .description = Gap between rows.
    .search = distance, padding, vertical

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: two sliders, marked X and Y: where the keyboard sits .search holds words that find this setting in the search box.
# Room: name about 32 letters, one line; description about 40 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keyboard-position
# Means: says what the setting does
# Room: about 40 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keyboard-position, single words separated by commas
# Room: 6 words at most
settings-keyboard-position = Offset X / Y
    .description = Shifts the keyboard horizontally (X) and vertically (Y).
    .search = position, center, horizontal, vertical

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: how far apart the left and right halves of the keyboard are .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keyboard-halves-gap
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keyboard-halves-gap, single words separated by commas
# Room: 6 words at most
settings-keyboard-halves-gap = Split
    .description = Splits the keyboard into two halves with this gap.
    .search = separate, divide, apart

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: how large the letters drawn on keys are. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-key-letter-size
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-key-letter-size, single words separated by commas
# Room: 6 words at most
settings-key-letter-size = Label size
    .description = Size of the letters on keys.
    .search = font, text, character

# Where: Settings, section settings-section-typing-keyboard, one setting row
# Means: how see-through the keys are while nobody presses them. The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-idle-key-opacity
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-idle-key-opacity, single words separated by commas
# Room: 6 words at most
settings-idle-key-opacity = Unpressed key opacity
    .description = Opacity of keys that are not pressed.
    .search = transparent, transparency, idle, alpha, appearing

# Where: Settings, in front of the upper slider of a row with two sliders (settings-keyboard-position, settings-judgment-nudge)
# Means: the sideways direction
# Room: 1 letter
settings-first-axis-letter = X

# Where: Settings, in front of the lower slider of such a row
# Means: the up and down direction
# Room: 1 letter
settings-second-axis-letter = Y

## Pausing and retrying

# Where: Settings, section settings-section-during-play, one setting row
# Means: when on, one press of Esc pauses; when off, Esc must be held .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-pause-without-holding
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-pause-without-holding, single words separated by commas
# Room: 6 words at most
settings-pause-without-holding = Instant pause
    .description = Pause immediately when pressing Esc.
    .search = pause, hold, escape, quit, immediate, menu

# Where: Settings, section settings-section-during-play, one setting row
# Means: the time Esc is held before the game pauses. .description-unavailable shows while the row is greyed out, and names the setting settings-pause-without-holding. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-pause-hold-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-pause-hold-time while the row is greyed out
# Means: says what the setting does and which other setting it needs
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-pause-hold-time, single words separated by commas
# Room: 6 words at most
settings-pause-hold-time = Hold to pause
    .description = How long Esc must be held.
    .description-unavailable = How long Esc must be held. Needs Instant pause off.
    .search = pause, hold, escape, quit, delay, menu

# Where: Settings, section settings-section-during-play, one setting row
# Means: the time the ` key (above Tab) is held before the song restarts .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-retry-hold-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-retry-hold-time, single words separated by commas
# Room: 6 words at most
settings-retry-hold-time = Hold to retry
    .description = How long ` must be held.
    .search = retry, restart, hold, delay, backtick, tilde

## Coming notes

# Where: Settings, section settings-section-during-play, one setting row
# Means: how early before its hit time a note starts to show on its key .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-note-lead-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-note-lead-time, single words separated by commas
# Room: 6 words at most
settings-note-lead-time = Approach time
    .description = How long a note takes to reach its key.
    .search = ar, rate, speed, fast, slow

# Where: Settings, section settings-section-during-play, one setting row
# Means: the shape that closes in on a key to show the hit time runs the other way round .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-backward-timing-ring
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-backward-timing-ring, single words separated by commas
# Room: 6 words at most
settings-backward-timing-ring = Reverse approach
    .description = Approach indicators expand outward from the key.
    .search = invert, inverse, grow

# Where: Settings, section settings-section-during-play, one setting row
# Means: the timing shape runs backwards for notes that are held, not for taps. Switching it on switches settings-both-timing-rings off; the name of that setting appears in the description. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-backward-hold-rings
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-backward-hold-rings, single words separated by commas
# Room: 6 words at most
settings-backward-hold-rings = Mixed approach
    .description = Reverses hold notes only. Turns Combined approach off.
    .search = invert, inverse

# Where: Settings, section settings-section-during-play, one setting row
# Means: both directions of the timing shape are drawn at once. Switching it on switches settings-backward-hold-rings off; the name of that setting appears in the description. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-both-timing-rings
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-both-timing-rings, single words separated by commas
# Room: 6 words at most
settings-both-timing-rings = Combined approach
    .description = Shows normal and reversed indicators together. Turns Mixed approach off.
    .search = both, double, dual

# Where: Settings, section settings-section-during-play, one setting row
# Means: the size of the closing timing shape at the moment it shows up .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-ring-starting-size
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-ring-starting-size, single words separated by commas
# Room: 6 words at most
settings-ring-starting-size = Approach start scale
    .description = How large the indicator is when it appears.
    .search = size, circle, ring

# Where: Settings, section settings-section-during-play, one setting row
# Means: how the speed of the closing timing shape changes on its way. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-ring-curve
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-ring-curve, single words separated by commas
# Room: 6 words at most
settings-ring-curve = Approach easing
    .description = The curve the indicator follows while closing in.
    .search = ease, animation, linear, bounce

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: constant speed. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-linear = Linear

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: starts slow, ends fast. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-cubic-in = Cubic in

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: starts fast, ends slow. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-cubic-out = Cubic out

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: slow at both ends, moderate curve. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-cubic-inout = Cubic in-out

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: starts very slow, ends very fast. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-expo-in = Expo in

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: starts very fast, ends very slow. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-expo-out = Expo out

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: slow at both ends, steep curve. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-expo-inout = Expo in-out

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: bounces like a ball as it arrives. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-bounce-out = Bounce out

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: goes a little past the end and comes back. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-overshoot = Back out

# Where: Settings, section settings-section-during-play, a choice in the list of settings-ring-curve
# Means: a motion curve: moves in jumps, like a ticking beat counter. The other game uses the same curve names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-ring-curve-stepped = Metronome

## Notes appearing and disappearing

# Where: Settings, section settings-section-during-play, one setting row
# Means: how long a note takes to become fully visible. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-note-appear-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-note-appear-time, single words separated by commas
# Room: 6 words at most
settings-note-appear-time = Note fade in
    .description = Time a note takes to appear.
    .search = fadein, opacity, alpha

# Where: Settings, section settings-section-during-play, one setting row
# Means: how long a hit note takes to vanish. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-note-vanish-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-note-vanish-time, single words separated by commas
# Room: 6 words at most
settings-note-vanish-time = Note fade out
    .description = Time a note takes to disappear after a hit.
    .search = fadeout, opacity, alpha, vanish

# Where: Settings, section settings-section-during-play, one setting row
# Means: the timing shape disappears before the hit time, which makes the game harder .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-ring-vanishing-early
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-ring-vanishing-early, single words separated by commas
# Room: 6 words at most
settings-ring-vanishing-early = Hidden approach
    .description = Approach indicators fade out before reaching the key.
    .search = hd, invisible, vanish

# Where: Settings, section settings-section-during-play, one setting row
# Means: how early on its way the timing shape finishes fading out; greyed out unless settings-ring-vanishing-early is on, and the description names that setting .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-ring-vanish-point
# Means: says what the setting does and which other setting it needs
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-ring-vanish-point, single words separated by commas
# Room: 6 words at most
settings-ring-vanish-point = Hidden fade point
    .description = How early the indicator finishes fading out. Needs Hidden approach.
    .search = hd, invisible, distance

## Screen response to presses and hits

# Where: Settings, section settings-section-during-play, one setting row
# Means: pressed keys move down a little. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-key-press-motion
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-key-press-motion, single words separated by commas
# Room: 6 words at most
settings-key-press-motion = Key press animation
    .description = Keys dip when pressed.
    .search = bounce, shrink, effect

# Where: Settings, section settings-section-during-play, one setting row
# Means: strength of the light around a key while it is pressed. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-pressed-key-light
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-pressed-key-light, single words separated by commas
# Room: 6 words at most
settings-pressed-key-light = Key press glow
    .description = Glow around a pressed key.
    .search = light, shine, bloom, halo

# Where: Settings, section settings-section-during-play, one setting row
# Means: strength of the light that flashes when a note is hit. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-note-hit-light
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-note-hit-light, single words separated by commas
# Room: 6 words at most
settings-note-hit-light = Hit glow
    .description = Glow when a note is hit.
    .search = light, shine, bloom, flash

# Where: Settings, section settings-section-during-play, one setting row
# Means: small flying bits on each hit. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-hit-particles
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-hit-particles, single words separated by commas
# Room: 6 words at most
settings-hit-particles = Particles
    .description = Particle effects when a note is hit.
    .search = sparks, burst, explosion

# Where: Settings, section settings-section-during-play, one setting row
# Means: where the word that rates each hit (the judgment) is shown .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-judgment-position
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-judgment-position, single words separated by commas
# Room: 6 words at most
settings-judgment-position = Judgment position
    .description = Where hit judgments appear.
    .search = where, location, place, top, popup

# Where: Settings, section settings-section-during-play, a choice in the list of settings-judgment-position
# Means: one fixed place on the playfield (above the keyboard in RhythmTyper, centered in the lanes in Mania)
# Room: about 20 letters, one line (dropdown list and closed box)
settings-judgment-position-playfield = Fixed position

# Where: Settings, section settings-section-during-play, a choice in the list of settings-judgment-position
# Means: at the key that was hit
# Room: about 20 letters, one line (dropdown list and closed box)
settings-judgment-position-note = On each note

# Where: Settings, section settings-section-during-play, one setting row
# Means: size of the hit rating words .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-judgment-size
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-judgment-size, single words separated by commas
# Room: 6 words at most
settings-judgment-size = Judgment size
    .description = How large hit judgments are.
    .search = scale, bigger, smaller, font, text, popup

# Where: Settings, section settings-section-during-play, one setting row
# Means: two sliders, marked X and Y; greyed out unless settings-judgment-position-playfield is chosen. .description-unavailable shows while greyed out and names that choice. .search holds words that find this setting in the search box.
# Room: name about 32 letters, one line; description about 40 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-judgment-nudge
# Means: says what the setting does
# Room: about 40 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-judgment-nudge while the row is greyed out
# Means: says what the setting does and which choice it needs
# Room: about 40 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-judgment-nudge, single words separated by commas
# Room: 6 words at most
settings-judgment-nudge = Judgment offset X / Y
    .description = Shifts the judgment horizontally (X) and vertically (Y).
    .description-unavailable = Shifts the judgment horizontally (X) and vertically (Y). Needs Fixed position.
    .search = position, move, place, horizontal, vertical

# Where: Settings, section settings-section-during-play, one setting row
# Means: no word is shown for the two best hit ratings; their names must match play.ftl. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-best-judgments-off
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-best-judgments-off, single words separated by commas
# Room: 6 words at most
settings-best-judgments-off = Hide perfect judgments
    .description = Hide the marvelous and perfect judgment text.
    .search = judgement, popup, marvellous

# Where: Settings, section settings-section-during-play, one setting row
# Means: whether the word for the very best hit rating is shown; its name must match play.ftl. .description-unavailable shows while greyed out and names settings-best-judgments-off. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-top-judgment-shown
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-top-judgment-shown while the row is greyed out
# Means: says what the setting does and which other setting it needs
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-top-judgment-shown, single words separated by commas
# Room: 6 words at most
settings-top-judgment-shown = Show marvelous
    .description = Show the marvelous judgment text.
    .description-unavailable = Show the marvelous judgment text. Needs Hide perfect judgments off.
    .search = judgement, marvellous, popup

## Typed text parts and storyboards

# Where: Settings, section settings-section-during-play, one setting row
# Means: how long a part with running text takes to appear and disappear. At zero the value reads common-switch-off. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-typing-fade-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-typing-fade-time, single words separated by commas
# Room: 6 words at most
settings-typing-fade-time = Typing section fade
    .description = How long typing sections fade in and out.
    .search = typing, text, lyrics, fade, opacity

# Where: Settings, section settings-section-during-play, one setting row
# Means: a sign that warns while the Caps Lock key is on. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-caps-lock-warning
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-caps-lock-warning, single words separated by commas
# Room: 6 words at most
settings-caps-lock-warning = Caps lock indicator
    .description = Shows when Caps Lock is on during typing sections.
    .search = caps, capital, uppercase, typing, warning

# Where: Settings, section settings-section-during-play, one setting row
# Means: the keyboard key that opens a box for typing that does not count for the score. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-free-typing-key
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-free-typing-key, single words separated by commas
# Room: 6 words at most
settings-free-typing-key = Free typing key
    .description = Opens an unscored Typing Box during gameplay.
    .search = typing, text, chat, keybind, hotkey, shortcut

# Where: Settings, section settings-section-during-play, one setting row
# Means: whether the animated pictures that come with a song are drawn; hit rating is the same either way. A mention of the off state must use the same word as common-switch-off. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-storyboard-effects
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-storyboard-effects, single words separated by commas
# Room: 6 words at most
settings-storyboard-effects = Storyboard visuals
    .description = Show storyboard effects. Off hides them without changing judging.
    .search = storyboard, effects, visuals, sprites, animation, background

## Player and scores

# Where: Settings, section settings-section-during-play, one setting row
# Means: the player's own name, typed into a text box .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-player-name
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-player-name, single words separated by commas
# Room: 6 words at most
settings-player-name = Player name
    .description = Shown on your profile and local score cards.
    .search = player, avatar, replay, profile, handle, username

# Where: Settings, section settings-section-during-play, one setting row; its name also titles the toasts about the picture
# Means: the picture shown for the player. 'Avatars' is the name of a folder on disk (settings-picture-folder). The button profile-choose-picture types profile-picture-search-query into the search box, which must find this row. .search holds words that find this setting
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-profile-picture
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-profile-picture, single words separated by commas
# Room: 6 words at most
settings-profile-picture = Avatar
    .description = Choose an image from the Avatars folder, or use your initial.
    .search = picture, photo, icon, pfp, initial, portrait

# Where: Settings, section settings-section-during-play, a choice in the list of settings-profile-picture
# Means: no picture: the first letter of the player's name is drawn instead. The other choices are image file names.
# Room: about 20 letters, one line (dropdown list and closed box)
settings-profile-picture-initials = Use initials

# Where: Settings, section settings-section-during-play, one setting row
# Means: the row for adding a new picture. .description-drop replaces the description where the system has no file window, and is also sent as a pop-up message. PNG, JPEG and WebP are file types. .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-picture-file
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .description-drop
# Where: Settings, under the name settings-picture-file, and the pop-up message where the system has no file window
# Means: says where to put a picture by hand
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-picture-file, single words separated by commas
# Room: 6 words at most
settings-picture-file = Import avatar
    .description = Copy a PNG, JPEG or WebP image into Avatars and select it.
    .description-drop = Put PNG, JPEG or WebP images in the Avatars folder.
    .search = picture, upload, png, jpeg, webp, pfp

# Where: Settings, section settings-section-during-play, the button on the row settings-picture-file
# Means: opens a file window to pick a picture
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-choose-picture-file = Import image…

# Where: Settings, section settings-section-during-play, one setting row; its name also titles the toast settings-picture-folder-failed
# Means: the folder on disk where the pictures are kept. The name also titles a pop-up message. .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-picture-folder
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-picture-folder, single words separated by commas
# Room: 6 words at most
settings-picture-folder = Avatars folder
    .description = Open the local folder where avatars are saved.
    .search = picture, directory, browse, files, local, pfp

# Where: Settings, section settings-section-during-play, one setting row
# Means: scores are shown as judged at the usual level of judging, whatever level they were played at. R7 is the name of that level. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-comparison-level-scores
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-comparison-level-scores, single words separated by commas
# Room: 6 words at most
settings-comparison-level-scores = Standardize scores to R7
    .description = Show R7 accuracy and grades by default.
    .search = r7, standard, scores, leaderboard, grade, compare

## Note colours by beat

# Where: Settings, section settings-section-note-colours, one setting row
# Means: notes get a colour that tells where in the musical beat they fall. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-beat-colouring
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-beat-colouring, single words separated by commas
# Room: 6 words at most
settings-beat-colouring = Snap coloring
    .description = Color notes by their beat position. Customize colors in the Skin Editor; overridden by active skins.
    .search = colour, divisor, rhythm, tick

# Where: Settings, section settings-section-note-colours, one setting row
# Means: how a note that is not exactly on a beat line is assigned to one; the description names the three choices, which must match common-beat-rounding-closest, common-beat-rounding-following and common-beat-rounding-song-grid. .search holds words that find this setting
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-beat-rounding
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-beat-rounding, single words separated by commas
# Room: 6 words at most
settings-beat-rounding = Snap mode
    .description = How a note's beat snap is picked: nearest, forward, or global grid.
    .search = divisor, colour

# Where: Settings, section settings-section-note-colours, one setting row
# Means: held notes are coloured by beat as well .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-hold-beat-colouring
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-hold-beat-colouring, single words separated by commas
# Room: 6 words at most
settings-hold-beat-colouring = Hold note snap coloring
    .description = Color hold note rings by beat snap too. Overridden by active skins.
    .search = colour, long, ln

# Where: Settings, section settings-section-note-colours, one setting row
# Means: notes that must be pressed at the same moment get a special colour .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-together-note-colour
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-together-note-colour, single words separated by commas
# Room: 6 words at most
settings-together-note-colour = Simultaneous notes
    .description = Color notes hit at the same time. Customize the color in the Skin Editor; overridden by active skins.
    .search = chord, jump, double, colour

# Where: Settings, section settings-section-note-colours, one setting row
# Means: held notes are left out when deciding which notes are pressed together. The skin editor shows the same setting. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings and skin editor, under the name settings-together-ignore-holds
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-together-ignore-holds, single words separated by commas
# Room: 6 words at most
settings-together-ignore-holds = Ignore holds
    .description = Holds do not count as simultaneous notes.
    .search = chord, long, ln, exclude

## Volume

# Where: Settings, section settings-section-sound; also the name under the large dial of the volume control at the left edge, over any screen
# Means: volume of everything at once .search holds words that find this setting in the search box.
# Room: about 14 letters under the dial
# .description
# Where: Settings, under the name settings-overall-volume
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-overall-volume, single words separated by commas
# Room: 6 words at most
settings-overall-volume = Master
    .description = Overall volume.
    .search = sound, mute, loud, quiet

# Where: Settings, section settings-section-sound; also the name under the second dial of the volume control
# Means: volume of the songs .search holds words that find this setting in the search box.
# Room: about 10 letters under the dial
# .description
# Where: Settings, under the name settings-music-volume
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-music-volume, single words separated by commas
# Room: 6 words at most
settings-music-volume = Music
    .description = Volume of song music.
    .search = song, track, bgm, mute

# Where: Settings, section settings-section-sound; also the name under the third dial of the volume control
# Means: volume of the sounds played on hits .search holds words that find this setting in the search box.
# Room: about 10 letters under the dial
# .description
# Where: Settings, under the name settings-hit-sound-volume
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-hit-sound-volume, single words separated by commas
# Room: 6 words at most
settings-hit-sound-volume = Hitsounds
    .description = Volume of hit sounds.
    .search = sfx, effects, clap, mute

# Where: Settings, section settings-section-sound; also the name under the fourth dial of the volume control
# Means: volume of the sounds menus make .search holds words that find this setting in the search box.
# Room: about 10 letters under the dial
# .description
# Where: Settings, under the name settings-menu-click-volume
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-menu-click-volume, single words separated by commas
# Room: 6 words at most
settings-menu-click-volume = Buttons
    .description = Volume of menu clicks.
    .search = ui, interface, sfx, mute

# Where: Settings, section settings-section-sound, one setting row
# Means: keeps song pitch steady when playback speed changes; off lets pitch rise and fall with speed. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keep-pitch
# Means: says what the setting does when on and when off
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keep-pitch, single words separated by commas
# Room: 6 words at most
settings-keep-pitch = Keep pitch
    .description = Keep the song's pitch steady at different speeds. Turn off so pitch rises and falls with speed.
    .search = nightcore, daycore, speed, rate, tone

## Timing and judging

# Where: Settings, section settings-section-timing, one setting row
# Means: moves the sound earlier or later to make up for the computer's delay; in milliseconds. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-music-timing-shift
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-music-timing-shift, single words separated by commas
# Room: 6 words at most
settings-music-timing-shift = Audio offset
    .description = Adjusts audio sync relative to hit timing.
    .search = latency, sync, lag, delay, calibration

# Where: Settings, section settings-section-timing, one setting row
# Means: moves what is drawn earlier or later to make up for screen delay. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-visual-timing-shift
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-visual-timing-shift, single words separated by commas
# Room: 6 words at most
settings-visual-timing-shift = Visual offset
    .description = Shifts visual note timing without changing hit windows.
    .search = latency, sync, lag, display, calibration

# Where: Settings, section settings-section-timing, one setting row
# Means: an extra correction used only when rating the letting go of a held note; refers to settings-music-timing-shift .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-release-timing-shift
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-release-timing-shift, single words separated by commas
# Room: 6 words at most
settings-release-timing-shift = Release offset
    .description = Added to the audio offset when judging hold releases.
    .search = hold, ln, late, early

# Where: Settings, section settings-section-timing, one setting row
# Means: pause before a song begins. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-start-wait-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-start-wait-time, single words separated by commas
# Room: 6 words at most
settings-start-wait-time = Initial delay
    .description = Pause before a song starts.
    .search = start, lead, countdown, intro

# Where: Settings, section settings-section-timing, one setting row
# Means: pause before a restarted song begins. The game also uses this entry as the name of the setting in the report of settings-section-bring-over (first column). .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-retry-wait-time
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-retry-wait-time, single words separated by commas
# Room: 6 words at most
settings-retry-wait-time = Retry delay
    .description = Wait before a retry starts.
    .search = restart, reset, again

# Where: Settings, section settings-section-timing, one setting row; the mod menu has a row with the same name and description
# Means: the game's own name for its scale of timing strictness, levels R1 to R13. RhythmTyper is the typing mode. The mod menu has a row with the same name and description. .description-unavailable shows while greyed out and names the setting settings-rhythm-typer-numbers. .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings and mod menu, under the name settings-judging-strictness
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-judging-strictness while the row is greyed out
# Means: says what the setting does and which other setting it needs
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-judging-strictness, single words separated by commas
# Room: 6 words at most
settings-judging-strictness = Rhythm Judge
    .description = How strict hit timing is in RhythmTyper.
    .description-unavailable = How strict hit timing is in RhythmTyper. Needs Official star rating & pp off.
    .search = judge, od, difficulty, windows, accuracy, level

# Where: Settings, section settings-section-timing, a choice in the list of settings-judging-strictness; the mod menu lists the same
# Means: the most forgiving level. Levels without a remark show only their number
# Room: about 20 letters, one line (dropdown list and closed box)
# $level: the level number with its letter, such as R1, R7 or R13
settings-judging-strictness-loosest = { $level } (easiest)

# Where: Settings, section settings-section-timing, a choice in the list of settings-judging-strictness; the mod menu lists the same
# Means: the level used when the game is new and for comparing plays. Levels without a remark show only their number
# Room: about 20 letters, one line (dropdown list and closed box)
# $level: the level number with its letter, such as R1, R7 or R13
settings-judging-strictness-default = { $level } (standard)

# Where: Settings, section settings-section-timing, a choice in the list of settings-judging-strictness; the mod menu lists the same
# Means: the least forgiving level. Levels without a remark show only their number
# Room: about 20 letters, one line (dropdown list and closed box)
# $level: the level number with its letter, such as R1, R7 or R13
settings-judging-strictness-tightest = { $level } (strictest)

# Where: Settings, section settings-section-timing, one setting row; the mod menu shows the same name and description on its row for this switch
# Means: replaces each chart's timing strictness number (OD, overall difficulty) with one the player picks; typing mode, and only while the rating system of Rhythm Typer is chosen. RhythmTyper is the name of that mode. .description-unavailable shows while greyed out and names settings-rhythm-typer-numbers. .search holds words that find this setting
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings and mod menu, under the name settings-forced-difficulty
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-forced-difficulty while the row is greyed out
# Means: says what the setting does and which other setting it needs
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-forced-difficulty, single words separated by commas
# Room: 6 words at most
settings-forced-difficulty = OD override
    .description = Judges and rates every RhythmTyper chart at this OD.
    .description-unavailable = Judges and rates every RhythmTyper chart at this OD. Needs Official star rating & pp on.
    .search = od, overall, difficulty, windows, strict, accuracy

# Where: Settings, section settings-section-timing, one setting row
# Means: the number used by settings-forced-difficulty, 0 to 11. The two longer descriptions show while greyed out; they name the settings settings-rhythm-typer-numbers and settings-forced-difficulty. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-forced-difficulty-value
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .description-switch-first
# Where: Settings, under the name settings-forced-difficulty-value while the switch settings-forced-difficulty is off
# Means: says what the setting does and which switch it needs
# Room: about 42 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-forced-difficulty-value while the rating system rules the row out
# Means: says what the setting does and which other setting it needs
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-forced-difficulty-value, single words separated by commas
# Room: 6 words at most
settings-forced-difficulty-value = OD override value
    .description = The OD every RhythmTyper chart is judged and rated at.
    .description-unavailable = The OD every RhythmTyper chart is judged and rated at. Needs Official star rating & pp on.
    .description-switch-first = The OD every RhythmTyper chart is judged and rated at. Needs OD override on.
    .search = od, overall, difficulty, windows, value, strict

# Where: Settings, section settings-section-timing, one setting row
# Means: the row that leads to the rulesets screen .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-scoring-rule-sets
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-scoring-rule-sets, single words separated by commas
# Room: 6 words at most
settings-scoring-rule-sets = Manage rulesets
    .description = Choose, compare, or customize timing and accuracy rulesets.
    .search = rulesets, timing, judge, windows, custom, accuracy

# Where: Settings, section settings-section-timing, the button on the row settings-scoring-rule-sets
# Means: opens the rulesets screen
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-open-rulesets = Rulesets…

## The game window and redraw speed

# Where: Settings, section settings-section-screen, one setting row
# Means: whether the game runs in a window or fills the screen .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-window-mode
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-window-mode, single words separated by commas
# Room: 6 words at most
settings-window-mode = Window mode
    .description = How the game window is shown.
    .search = fullscreen, windowed, screen

# Where: Settings, section settings-section-screen, a choice in the list of settings-window-mode
# Means: the game sits in a normal window
# Room: about 20 letters, one line (dropdown list and closed box)
settings-window-mode-windowed = Windowed

# Where: Settings, section settings-section-screen, a choice in the list of settings-window-mode
# Means: the game covers the whole screen
# Room: about 20 letters, one line (dropdown list and closed box)
settings-window-mode-fullscreen = Fullscreen

# Where: Settings, section settings-section-screen, one setting row
# Means: how many pictures per second the game may draw at most. The three descriptions belong to the three kinds of choice: matched to the screen, a multiple of the screen, no cap. .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description-multiple
# Where: Settings, under the name settings-frame-limit while the choice is a multiple of the screen
# Means: says what the chosen limit does
# Room: about 50 letters a line, 3 lines at most
# $fps: a number of frames per second, such as 240
# .description-screen-match
# Where: Settings, under the name settings-frame-limit while the choice is matched to the screen
# Means: says what the chosen limit does
# Room: about 50 letters a line, 3 lines at most
# .description-uncapped
# Where: Settings, under the name settings-frame-limit while there is no cap
# Means: says what the chosen limit does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-frame-limit, single words separated by commas
# Room: 6 words at most
settings-frame-limit = Frame limit
    .description-screen-match = Draws one frame for each screen refresh.
    .description-multiple = Draws up to { $fps ->
            [one] { $fps } frame
           *[other] { $fps } frames
        } a second.
    .description-uncapped = Draws as many frames as it can; uses more power.
    .search = fps, vsync, framerate, performance, lag, unlimited

# Where: Settings, section settings-section-screen, a choice in the list of settings-frame-limit
# Means: draws in step with the screen; a common technical name
# Room: about 20 letters, one line (dropdown list and closed box)
settings-frame-limit-screen-match = VSync

# Where: Settings, section settings-section-screen, a choice in the list of settings-frame-limit
# Means: a cap of so many times the screen refresh rate, with the resulting number
# Room: about 20 letters, one line (dropdown list and closed box)
# $multiple: 2, 4 or 8
# $fps: the frames per second that gives, such as 480
settings-frame-limit-multiple = { $multiple }x ({ $fps } FPS)

# Where: Settings, section settings-section-screen, a choice in the list of settings-frame-limit
# Means: no cap at all
# Room: about 20 letters, one line (dropdown list and closed box)
settings-frame-limit-uncapped = Unlimited

# Where: Settings, section settings-section-screen, one setting row
# Means: a small number of frames per second is drawn during the game .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-frame-counter
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-frame-counter, single words separated by commas
# Room: 6 words at most
settings-frame-counter = Show FPS
    .description = Show the frame rate in a corner of the screen.
    .search = framerate, counter, performance, overlay

## Which difficulty and score numbers are shown

# Where: Settings, section settings-section-difficulty-numbers, one setting row
# Means: when on, the other game's own difficulty stars and performance points are shown; when off, OpenRT's own two numbers, named in the description with their short forms. The description says what the off state gives, with the same word for off as common-switch-off. .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-rhythm-typer-numbers
# Means: says what the switch gives while it is off
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-rhythm-typer-numbers, single words separated by commas
# Room: 6 words at most
settings-rhythm-typer-numbers = Official star rating & pp
    .description = Use Rhythm Typer stars & pp instead of Rhythm Rating (RR) and Rhythm Score (RS).
    .search = stars, difficulty, sr, points, ranked

## Settings from the other game

# Where: Settings, section settings-section-bring-over, one setting row
# Means: the row for reading a settings file of the other game Rhythm Typer. .description-drop replaces the description where the system has no file window, and is also sent as a pop-up message. .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-other-game-file
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .description-drop
# Where: Settings, under the name settings-other-game-file, and the pop-up message where the system has no file window
# Means: says to drop the file onto the window
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-other-game-file, single words separated by commas
# Room: 6 words at most
settings-other-game-file = Rhythm Typer settings
    .description = Choose a settings file exported from Rhythm Typer.
    .description-drop = Drop the settings file exported from Rhythm Typer onto the window.
    .search = rt, transfer, migrate, copy

# Where: Settings, section settings-section-bring-over, the button on the row settings-other-game-file
# Means: opens a file window to pick the settings file
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-choose-settings-file = Import Rhythm Typer settings…

## Folders the player connected

# Where: Settings, section settings-section-bring-over, one setting row
# Means: the row for adding a folder of songs that stays where it is, nothing is copied; a chart is one playable song file. .description-no-picker replaces the description where the system has no folder window and is also sent as a toast; library.json is a file name. .search holds words that find this setting
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-new-song-folder
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .description-no-picker
# Where: Settings, under the name settings-new-song-folder, and the toast where the system has no folder window
# Means: says how to add a folder by hand
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-new-song-folder, single words separated by commas
# Room: 6 words at most
settings-new-song-folder = Add song folder
    .description = Read songs from an existing folder without copying files.
    .description-no-picker = No folder picker is available on this system. Add song folders in library.json.
    .search = song, folder, mount, external, library, charts

# Where: Settings, section settings-section-bring-over, the button on the row settings-new-song-folder
# Means: opens a folder window
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-add-song-folder = Add folder…

# Where: Settings, section settings-section-bring-over, one setting row, and the title of the toasts about it
# Means: the songs of the game osu!lazer on this computer, which can be played here without copying them. A switch, or the button settings-choose-osu-lazer-folder while the game does not find osu!lazer. .search holds words that find this setting
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-osu-lazer-library
# Means: says what the switch does; shows until the songs are counted
# Room: about 48 letters a line, 3 lines at most
# .description-away
# Where: Settings, under the name settings-osu-lazer-library
# Means: the library was there before and is not now, mostly because its drive is not connected; the songs come back by themselves
# Room: about 48 letters a line, 3 lines at most
# .description-damaged
# Where: Settings, under the name settings-osu-lazer-library
# Means: the file in which osu!lazer lists its songs could not be read; the songs read before stay
# Room: about 48 letters a line, 3 lines at most
# .description-missing
# Where: Settings, under the name settings-osu-lazer-library, beside the button settings-choose-osu-lazer-folder
# Means: osu!lazer is not where it usually is, so the player has to say where
# Room: about 48 letters a line, 3 lines at most
# .description-no-picker
# Where: Settings, under the name settings-osu-lazer-library
# Means: as .description-missing, where the system has no folder window, so the button does nothing
# Room: about 48 letters a line, 3 lines at most
# .description-other-version
# Where: Settings, under the name settings-osu-lazer-library
# Means: osu!lazer is newer or older than OpenRT knows, so the songs read before stay and no new ones come
# Room: about 48 letters a line, 3 lines at most
# .description-songs
# Where: Settings, under the name settings-osu-lazer-library
# Means: how many songs osu!lazer has with charts of osu!mania, whether the switch is on or off; they stay where they are
# Room: about 48 letters a line, 3 lines at most
# $count: a number, such as 1,200
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-osu-lazer-library, single words separated by commas
# Room: 6 words at most
settings-osu-lazer-library = osu!lazer library
    .description = Play osu!mania songs from osu!lazer without copying files.
    .description-songs = { $count ->
        [one] { $count } osu!mania song found. No files are copied.
       *[other] { $count } osu!mania songs found. No files are copied.
    }
    .description-away = Library not found. Make sure its drive is connected.
    .description-other-version = OpenRT cannot read this version of osu!lazer.
    .description-damaged = The osu!lazer library could not be read. It may be damaged.
    .description-missing = osu!lazer was not found. Choose its data folder.
    .description-no-picker = osu!lazer was not found, and no folder picker is available on this system.
    .search = osu, lazer, osulazer, mania, songs, import

# Where: Settings, section settings-section-bring-over, the button on the row settings-osu-lazer-library
# Means: opens a folder window
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-choose-osu-lazer-folder = Choose folder…

# Where: Settings, section settings-section-bring-over, one setting row (one per added folder; the line under it is the full path)
# Means: one folder the player has added. .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# $folder: the last part of the folder path, such as Songs
# .description-away
# Where: Settings, under the name settings-song-folder, in place of the path
# Means: the folder was not there, or was empty, when the game last read the songs, mostly because its drive is not connected; F5 in Song Select reads them again
# Room: about 48 letters a line, 3 lines at most; a long path is cut
# $path: the full path of the folder
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-song-folder, single words separated by commas
# Room: 6 words at most
settings-song-folder = Song folder: { $folder }
    .description-away = Folder not found or empty. Make sure its drive is connected, then press F5 in Song Select. { $path }
    .search = song, folder, remove, unmount, external, library

# Where: Settings, section settings-section-bring-over, one setting row
# Means: as settings-song-folder, when two added folders have the same last part
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# $folder: the last part of the folder path
# $number: 2, 3 and so on
settings-song-folder-repeated = Song folder: { $folder } ({ $number })

# Where: Settings, under the name settings-song-folder, in place of the path
# Means: the folder is being searched; how many songs were found so far
# Room: description about 48 letters a line, 3 lines at most
# $count: a number, such as 1,200
settings-song-folder-searching = Searching: { $count } found

# Where: Settings, under the name settings-song-folder, in place of the path
# Means: the folder's songs are being read; how many are done, out of all
# Room: description about 48 letters a line, 3 lines at most
# $done: a number, such as 250
# $total: a number, such as 1,830
settings-song-folder-reading = Reading { $done } of { $total }

# Where: Settings, under the name settings-song-folder, in place of the path
# Means: some folders inside were not searched: too deep down, or the game may not open them
# Room: description about 48 letters a line, 3 lines at most
# $count: how many folders were left out
# $folder: the full path of the added folder
settings-song-folder-skipped = { $count ->
    [one] { $count } folder not read in { $folder }
   *[other] { $count } folders not read in { $folder }
}

# Where: Settings, section settings-section-bring-over, one setting row
# Means: stands in for a folder name when the path is blank; not expected to show in normal use
# Room: about 20 letters
settings-song-folder-unnamed = Folder

## Lane modes: general settings

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the speed of falling notes; the value is pixels per second .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-scroll-speed
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-scroll-speed, single words separated by commas
# Room: 6 words at most
settings-scroll-speed = Scroll speed
    .description = How fast notes move down the lanes.
    .search = scroll, speed, vsrg, notes, fast, slow

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: reverses the direction of the notes; the targets sit at the hit line .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-notes-rise-up
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-notes-rise-up, single words separated by commas
# Room: 6 words at most
settings-notes-rise-up = Upscroll
    .description = Notes travel upward toward receptors at the top.
    .search = upscroll, downscroll, direction, scroll, flip, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: some key counts have an extra turntable lane (scratch); this puts it left or right .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-scratch-side
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-scratch-side, single words separated by commas
# Room: 6 words at most
settings-scratch-side = Scratch side
    .description = Which side of the playfield holds scratch lanes.
    .search = scratch, turntable, side, left, right, vsrg

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-scratch-side
# Means: at the left edge
# Room: about 20 letters, one line (dropdown list and closed box)
settings-scratch-side-left = Left

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-scratch-side
# Means: at the right edge
# Room: about 20 letters, one line (dropdown list and closed box)
settings-scratch-side-right = Right

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the height of the line where notes are hit, as a percentage .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-hit-line-position
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-hit-line-position, single words separated by commas
# Room: 6 words at most
settings-hit-line-position = Receptor position
    .description = Vertical position of the receptors (85% uses the skin's default).
    .search = receptor, hitline, line, position, height, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: charts made for two halves, one for each hand, are drawn with a gap in the middle of the lanes; off draws them as one block
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-split-playfield
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-split-playfield, single words separated by commas
# Room: 6 words at most
settings-split-playfield = Split playfield
    .description = Adds a center gap between hands in Double Play.
    .search = split, playfield, gap, halves, double, hands

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: what the colors of Mania notes show: the lane a note falls in, or where in the musical beat it lies .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-mania-note-colours
# Means: says what the setting does; a skin can make this choice itself
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-mania-note-colours, single words separated by commas
# Room: 6 words at most
settings-mania-note-colours = Note colors
    .description = Color Mania notes by lane or by beat. A skin with its own setting overrides this while active.
    .search = colour, beat, lane, snap, timing, mania

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: what color a long note has after the player let go of it, in Mania .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-mania-let-go-colour
# Means: says what the color is used for
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-mania-let-go-colour, single words separated by commas
# Room: 6 words at most
settings-mania-let-go-colour = Released long note color
    .description = Color of a Mania long note after you release it early.
    .search = long, note, release, dropped, color, colour

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: how a long note looks while the player holds it again after letting go, in Mania .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-mania-held-again
# Means: says what the choice decides
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-mania-held-again, single words separated by commas
# Room: 6 words at most
settings-mania-held-again = Re-held long note style
    .description = How a long note looks if held again after an early release.
    .search = long, note, rehold, release, gray, grey

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the color of a long note held again; listed while settings-held-again-own-colour is chosen .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-mania-held-again-colour
# Means: says what the color is used for
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-mania-held-again-colour, single words separated by commas
# Room: 6 words at most
settings-mania-held-again-colour = Re-held long note color
    .description = Color of a Mania long note while you hold it again after releasing it.
    .search = long, note, rehold, custom, color, colour

# Where: Settings, one choice of settings-mania-held-again
# Means: the long note looks like one held from the start
# Room: about 24 letters, one line
settings-held-again-lights-up = Light up normally

# Where: Settings, one choice of settings-mania-held-again
# Means: the long note keeps the color it has after being let go
# Room: about 24 letters, one line
settings-held-again-as-let-go = Keep released color

# Where: Settings, one choice of settings-mania-held-again
# Means: the long note gets a color the player picks in settings-mania-held-again-colour
# Room: about 24 letters, one line
settings-held-again-own-colour = Use custom color

## Lane modes: settings for one key count

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: picks the key count (choices such as 4K or 7K+1) whose own settings the rows below change .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-edited-keymode
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-edited-keymode, single words separated by commas
# Room: 6 words at most
settings-edited-keymode = Keymode profile
    .description = Choose which keymode's overrides to edit.
    .search = keymode, profile, 4k, 7k, override, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: this key count gets its own note speed instead of settings-scroll-speed .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-own-scroll-speed
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-own-scroll-speed, single words separated by commas
# Room: 6 words at most
settings-own-scroll-speed = Custom scroll speed
    .description = Override the default scroll speed for this keymode.
    .search = custom, override, scroll, speed, keymode, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the note speed of this key count. .description-unavailable shows while greyed out and names settings-own-scroll-speed. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keymode-scroll-speed
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-keymode-scroll-speed while the row is greyed out
# Means: says what the setting does and which other setting it needs
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keymode-scroll-speed, single words separated by commas
# Room: 6 words at most
settings-keymode-scroll-speed = Keymode scroll speed
    .description = Scroll speed used only for this keymode.
    .description-unavailable = Scroll speed used only for this keymode. Needs Custom scroll speed on.
    .search = keymode, scroll, speed, override, profile, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: which way notes move for this key count; the other choices are common-scroll-down and common-scroll-up
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keymode-note-direction
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keymode-note-direction, single words separated by commas
# Room: 6 words at most
settings-keymode-note-direction = Keymode scroll direction
    .description = Use default or override scroll direction for this keymode.
    .search = keymode, upscroll, downscroll, direction, override, vsrg

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-note-direction
# Means: follow the general setting settings-notes-rise-up
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-note-direction-inherited = Use default

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: turntable lane side for this key count .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keymode-scratch-side
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keymode-scratch-side, single words separated by commas
# Room: 6 words at most
settings-keymode-scratch-side = Keymode scratch side
    .description = Use default or override scratch side for this keymode.
    .search = keymode, scratch, side, left, right, override

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-scratch-side
# Means: follow the general setting settings-scratch-side
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-scratch-side-inherited = Use default

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-scratch-side
# Means: at the left edge
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-scratch-side-left = Left

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-scratch-side
# Means: at the right edge
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-scratch-side-right = Right

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: whether this key count draws charts made for two halves with a gap in the middle; the general setting is settings-split-playfield
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keymode-split-playfield
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keymode-split-playfield, single words separated by commas
# Room: 6 words at most
settings-keymode-split-playfield = Keymode split playfield
    .description = Use default or override split playfield for this keymode.
    .search = keymode, split, playfield, gap, halves, override

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-split-playfield
# Means: follow the general setting settings-split-playfield
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-split-playfield-inherited = Use default

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-split-playfield
# Means: with a gap between the two halves
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-split-playfield-halves = Split

# Where: Settings, section settings-section-lane-modes, a choice in the list of settings-keymode-split-playfield
# Means: all lanes side by side without a gap
# Room: about 20 letters, one line (dropdown list and closed box)
settings-keymode-split-playfield-block = Joined

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: this key count gets its own hit line height instead of settings-hit-line-position .search holds words that find this setting in the search box.
# Room: name about 55 letters, one line; description about 65 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-own-hit-line
# Means: says what the setting does
# Room: about 65 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-own-hit-line, single words separated by commas
# Room: 6 words at most
settings-own-hit-line = Custom receptor position
    .description = Override the default receptor position for this keymode.
    .search = custom, override, receptor, position, keymode, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the hit line height of this key count. .description-unavailable shows while greyed out and names settings-own-hit-line. .search holds words that find this setting in the search box.
# Room: name about 34 letters, one line; description about 42 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keymode-hit-line
# Means: says what the setting does
# Room: about 42 letters a line, 3 lines at most
# .description-unavailable
# Where: Settings, under the name settings-keymode-hit-line while the row is greyed out
# Means: says what the setting does and which other setting it needs
# Room: about 42 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keymode-hit-line, single words separated by commas
# Room: 6 words at most
settings-keymode-hit-line = Keymode receptor position
    .description = Receptor position used only for this keymode.
    .description-unavailable = Receptor position used only for this keymode. Needs Custom receptor position on.
    .search = keymode, receptor, position, override, profile, vsrg

# Where: Settings, section settings-section-lane-modes, one setting row
# Means: the row that removes all own settings of the chosen key count .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-own-keymode-reset
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-own-keymode-reset, single words separated by commas
# Room: 6 words at most
settings-own-keymode-reset = Reset keymode overrides
    .description = Revert this keymode's overrides back to Mania defaults.
    .search = reset, default, clear, override, keymode, vsrg

# Where: Settings, section settings-section-lane-modes, the button on the row settings-own-keymode-reset
# Means: this key count goes back to the general settings
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-reset-keymode-settings = Reset overrides

# Where: title of a toast with the button common-take-back-change, after settings-reset-keymode-settings
# Means: this key count has no settings of its own any more
# Room: about 30 letters, one line
# .detail
# Where: body under settings-keymode-was-reset; the key Ctrl+Z takes the reset back
# Means: which key count uses the general settings now
# Room: about 50 letters, one line
# $keymode: common-mode-keys or common-mode-keys-scratch
settings-keymode-was-reset = Overrides reset
    .detail = { $keymode } uses the default settings again.

## Lane keys

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: picks the key count whose keys the rows below change .search holds words that find this setting in the search box.
# Room: name about 40 letters, one line; description about 50 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-keys-keymode
# Means: says what the setting does
# Room: about 50 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-keys-keymode, single words separated by commas
# Room: 6 words at most
settings-keys-keymode = Keymode
    .description = Choose which keymode's lane keys to edit.
    .search = keymode, keybinds, 4k, 7k, lanes, vsrg

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: the key that plays one lane, counted from the left .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# $lane: 1, 2, 3 and so on
# .description
# Where: Settings, under the name settings-lane-key
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# $lane: 1, 2, 3 and so on
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-lane-key, single words separated by commas
# Room: 6 words at most
settings-lane-key = Lane { $lane }
    .description = Key for lane { $lane }.
    .search = lane, keybind, key, column, controls, vsrg

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: the key for the single turntable lane .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-scratch-key
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-scratch-key and settings-scratch-key-numbered, single words separated by commas
# Room: 6 words at most
settings-scratch-key = Scratch
    .description = Primary key for the scratch lane.
    .search = scratch, keybind, lane, key, turntable, vsrg

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: the same row when there are two turntable lanes; search words as settings-scratch-key
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# $number: 1 or 2
# .description
# Where: Settings, under the name settings-scratch-key-numbered
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
settings-scratch-key-numbered = Scratch { $number }
    .description = Primary key for the scratch lane.

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: a second key for the same turntable lane, so two fingers can take turns .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-scratch-second-key
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-scratch-second-key and settings-scratch-second-key-numbered, single words separated by commas
# Room: 6 words at most
settings-scratch-second-key = Scratch alternate
    .description = Optional second key for alternating scratch presses.
    .search = scratch, alternate, dual, keybind, secondary, vsrg

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: the same row when there are two turntable lanes; search words as settings-scratch-second-key
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# $number: 1 or 2
# .description
# Where: Settings, under the name settings-scratch-second-key-numbered
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
settings-scratch-second-key-numbered = Scratch { $number } alternate
    .description = Optional second key for alternating scratch presses.

# Where: Settings, section settings-section-lane-keys, one setting row
# Means: the row that puts the standard keys back for the chosen key count .search holds words that find this setting in the search box.
# Room: name about 38 letters, one line; description about 48 letters a line, 3 lines at most
# .description
# Where: Settings, under the name settings-lane-keys-reset
# Means: says what the setting does
# Room: about 48 letters a line, 3 lines at most
# .search
# Where: not shown; typed into the search box of Settings
# Means: words that find settings-lane-keys-reset, single words separated by commas
# Room: 6 words at most
settings-lane-keys-reset = Reset keybinds
    .description = Restore default lane keys for this keymode.
    .search = reset, default, keybinds, keys, lanes, vsrg

# Where: Settings, section settings-section-lane-keys, the button on the row settings-lane-keys-reset
# Means: puts the standard keys back
# Room: the button grows with the text; about 20 letters keeps the row readable
settings-reset-lane-keys = Reset keybinds

# Where: title of a toast with the button common-take-back-change, after settings-reset-lane-keys
# Means: this key count has the standard keys again
# Room: about 30 letters, one line
# .detail
# Where: body under settings-lane-keys-were-reset; the key Ctrl+Z takes the reset back
# Means: which key count has the standard keys now
# Room: about 50 letters, one line
# $keymode: common-mode-keys or common-mode-keys-scratch
settings-lane-keys-were-reset = Keybinds reset
    .detail = { $keymode } uses the default lane keys again.

## Choosing a key

# Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), the button text
# Means: the game waits for the player to press the key to assign
# Room: about 15 letters; the button widens beyond
settings-key-waiting = Press a key…

# Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), the button text
# Means: no key is assigned
# Room: about 15 letters
settings-key-unbound = None

# Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
# Means: the player tried to remove the first key of a lane, which is not allowed
# Room: about 50 letters, one line
settings-lane-key-required = Primary lane needs a key

# Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
# Means: the pressed key was refused because the game already uses it (note keys, Esc and others)
# Room: about 50 letters, one line
settings-key-used-in-play = Used during play

# Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
# Means: the pressed key is of a kind that cannot play a lane, such as a function key
# Room: about 50 letters, one line
settings-lane-key-refused = Key cannot be bound to a lane

# Where: Settings, a row where a keyboard key is assigned (settings-section-lane-keys and settings-free-typing-key), small remark under the row
# Means: the pressed key already plays a different lane
# Room: about 50 letters, one line
settings-lane-key-taken = Already bound to another lane

## Around the rows: search, buttons, counts

# Where: Settings (side panel and full page), grey text in the empty search box
# Means: says what the box is for
# Room: about 25 letters, one line
settings-search-box = Search settings

# Where: Settings (side panel and full page), title over the rows while searching
# Means: the rows below are those found
# Room: about 13 letters, one line, cut off beyond
settings-search-results = Search results

# Where: Settings (side panel and full page), line under the title while searching
# Means: how many settings were found and in how many sections
# Room: about 80 letters in the panel, 110 on the full page, one line, cut off beyond; settings-search-other-mode may follow on the same line
# $settings: number found, such as 4
# $query: what the player typed
# $sections: number of sections, such as 2
settings-search-matches = { $settings ->
        [one] { $settings } setting matches "{ $query }" in { $sections ->
            [one] { $sections } section
           *[other] { $sections } sections
        }.
       *[other] { $settings } settings match "{ $query }" in { $sections ->
            [one] { $sections } section
           *[other] { $sections } sections
        }.
    }

# Where: Settings (side panel and full page), line under the title while searching
# Means: the search found nothing
# Room: about 80 letters, one line; settings-search-other-mode may follow
# $query: what the player typed
settings-search-empty = No settings match "{ $query }".

# Where: Settings (side panel and full page), added after settings-search-matches or settings-search-empty, one space between
# Means: settings of the other mode of play also fit the search but are hidden; the button settings-switch-listed-mode shows them, and the text names that button
# Room: what is left of the line, about 50 letters
# $count: number of hidden finds
# $mode: common-typing-mode or common-lane-mode
settings-search-other-mode = { $count ->
        [one] { $count } more match in { $mode } — switch Mode to view.
       *[other] { $count } more matches in { $mode } — switch Mode to view.
    }

# Where: Settings (side panel and full page), button at the foot of the section list; each press moves to the next choice
# Means: which mode of play has its settings listed; $mode is common-typing-mode, common-lane-mode or settings-listed-mode-all
# Room: about 18 letters, one line
# $mode: common-typing-mode, common-lane-mode or settings-listed-mode-all
settings-switch-listed-mode = Mode: { $mode }

# Where: Settings, full page, right end of the line of key hints
# Means: how many settings are listed in all
# Room: about 15 letters; left out when there is no room
# $count: such as 80
settings-setting-count = { $count ->
        [one] { $count } setting
       *[other] { $count } settings
    }

# Where: Settings side panel, words over the arrow button beside the search box while the pointer is on it
# Means: the button enlarges the panel to the whole screen
# Room: free, one line
settings-open-page-tip = Open as a full page

# Where: Settings full page, words over the arrow button beside the search box while the pointer is on it
# Means: the button shrinks the page to the side panel
# Room: free, one line
settings-open-panel-tip = Switch to side panel

# Where: as $mode in settings-switch-listed-mode
# Means: no mode is filtered out
# Room: about 8 letters
settings-listed-mode-all = All

## Key hints at the foot of the panel and page (the key itself is drawn beside the words)

# Where: Settings (side panel and full page), key hints at the foot
# Means: beside the up and down arrows while searching
# Room: about 16 letters; several hints share one line
settings-choose-result = Select result

# Where: Settings (side panel and full page), key hints at the foot
# Means: beside Enter while searching: shows the marked find in its own section
# Room: about 16 letters; several hints share one line
settings-open-result = Go to setting

# Where: Settings (side panel and full page), key hints at the foot
# Means: stands on a key cap while the game waits for a key, in front of settings-assign-key; names no particular key
# Room: about 16 letters; several hints share one line
settings-any-key = Any key

# Where: Settings (side panel and full page), key hints at the foot
# Means: beside settings-any-key: the pressed key gets assigned
# Room: about 16 letters; several hints share one line
settings-assign-key = Bind

# Where: Settings (side panel and full page), key hints at the foot
# Means: beside Backspace while the game waits for a key: the row ends up with no key
# Room: about 16 letters; several hints share one line
settings-remove-key = Clear

# Where: Settings, full page only, key hints at the foot
# Means: beside Enter on the row settings-other-game-file: opens the file window
# Room: about 16 letters; several hints share one line
settings-choose-file = Choose file

## Windows of the system and pop-up messages started from settings

# Where: toast under settings-picture-folder
# Means: the file manager could not be started on that folder; Avatars is the folder name
# Room: about 45 letters a line, wraps
settings-picture-folder-failed = Could not open the Avatars folder.

## Report: first column, the name of each setting of the other game that has no entry above

# Where: Report of settings-section-bring-over, first column of a line
# Means: the version number written in the file itself
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-file-version = File version

# Where: Report of settings-section-bring-over, first column of a line
# Means: the day the file was made
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-file-date = Export date

# Where: Report of settings-section-bring-over, first column of a line
# Means: volume of everything; here it is settings-overall-volume
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-overall-volume = Master volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: volume of songs; here it is settings-music-volume
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-music-volume = Music volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: how loud hit sounds are; here it is settings-hit-sound-volume
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hit-sound-volume = Hitsound volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: volume of menu sounds; here it is settings-menu-click-volume
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-menu-click-volume = Button volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: volume of the metronome
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-beat-click-volume = Metronome volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether the metronome ticks
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-beat-click-switch = Metronome

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether the metronome marks the first beat of a bar
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-first-beat-accent = Metronome downbeat

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether songs start playing by themselves in menus
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-music-autostart = Autoplay music

# Where: Report of settings-section-bring-over, first column of a line
# Means: sound stops while the game is not the window in use
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-silence-in-background = Mute when inactive

# Where: Report of settings-section-bring-over, first column of a line
# Means: hit sounds that come with a song
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-song-hit-sounds = Map hitsounds

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether hit sounds play at the moment written in the song instead of at the key press
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hit-sound-timing = Hitsounds on note time

# Where: Report of settings-section-bring-over, first column of a line
# Means: which collection of hit sounds is used
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hit-sound-pack = Hitsound set

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-release-timing-shift
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-release-timing-shift = Hold release offset

# Where: Report of settings-section-bring-over, first column of a line
# Means: timing corrections of songs shared over the internet
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-shared-timing-corrections = Online offsets

# Where: Report of settings-section-bring-over, first column of a line
# Means: where the on-screen keyboard sits, left to right
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-keyboard-sideways-position = Keyboard offset X

# Where: Report of settings-section-bring-over, first column of a line
# Means: where the on-screen keyboard sits, top to bottom
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-keyboard-height-position = Keyboard offset Y

# Where: Report of settings-section-bring-over, first column of a line
# Means: how far each key row is shifted sideways against the others
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-row-shifts = Row stagger

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-keyboard-halves-gap
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-keyboard-halves-gap = Keyboard split

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-keyboard-layout
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-keyboard-layout = Keyboard layout

# Where: Report of settings-section-bring-over, first column of a line
# Means: fixes the place of added keys on keyboards with up to 30 extra keys (the game calls them 30k)
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-extra-key-placing = Anchor extra keys to 30k

# Where: Report of settings-section-bring-over, first column of a line
# Means: the other game's name for how early notes show; here it is settings-note-lead-time
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-note-lead-time = Approach rate

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-ring-starting-size
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-starting-size = Approach circle start scale

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-backward-timing-ring
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-backward-timing-ring = Reverse approach circles

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-ring-vanishing-early
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-vanishing-early = Hidden

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-ring-vanish-point
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-vanish-point = Fade threshold

# Where: Report of settings-section-bring-over, first column of a line
# Means: how round the corners of rounded keys are
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-corner-rounding = Corner radius

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-idle-key-opacity
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-idle-key-opacity = Appearing keys opacity

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether song pictures are drawn out of focus
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-soft-focus-backgrounds = Blur backgrounds

# Where: Report of settings-section-bring-over, first column of a line
# Means: the drawing of the sound wave along the time bar of the song editor
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-editor-sound-graph = Timeline waveform

# Where: Report of settings-section-bring-over, first column of a line
# Means: how thick the lines between linked notes are
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-note-link-thickness = Bridge thickness

# Where: Report of settings-section-bring-over, first column of a line
# Means: length of the spikes drawn on mines (notes not to hit)
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-mine-spike-length = Mine spike length

# Where: Report of settings-section-bring-over, first column of a line
# Means: how long burst notes (a fast run on one key) take to disappear
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-burst-note-vanishing = Burst note fade

# Where: Report of settings-section-bring-over, first column of a line
# Means: light effects on hits; an old switch
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hit-light-effects = Glow hit effects

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether sliders allow unusual values
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-wider-value-ranges = Extended limits

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-forced-difficulty
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-forced-difficulty-switch = Custom OD switch

# Where: Report of settings-section-bring-over, first column of a line
# Means: how long the timing shape takes to become visible; removed from the other game
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-appear-time = Approach circle fade in

# Where: Report of settings-section-bring-over, first column of a line
# Means: an outdated switch for colouring notes by beat
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-beat-colouring = Snap coloring (old switch)

# Where: Report of settings-section-bring-over, first column of a line
# Means: playing songs faster or slower
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-speed-change = Rate change

# Where: Report of settings-section-bring-over, first column of a line
# Means: playing by touching the screen
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-touch-screen-play = Touchscreen input

# Where: Report of settings-section-bring-over, first column of a line
# Means: a game modifier that reverses the song or notes (a mod)
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-reverse-modifier = Reverse mod

# Where: Report of settings-section-bring-over, first column of a line
# Means: a modifier that puts notes on random keys
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-random-note-modifier = Random note placement

# Where: Report of settings-section-bring-over, first column of a line
# Means: a modifier that flips the keys from side to side
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-mirror-sideways = Mirror left to right

# Where: Report of settings-section-bring-over, first column of a line
# Means: a modifier that flips the key rows
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-mirror-upside-down = Mirror top to bottom

# Where: Report of settings-section-bring-over, first column of a line
# Means: the speed factor the player picked for songs
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-chosen-song-speed = Custom rate

# Where: Report of settings-section-bring-over, first column of a line
# Means: the sound keeps its pitch when the speed changes
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-tone-unchanged = Keep pitch

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-forced-difficulty-value
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-chosen-difficulty-value = Custom OD

# Where: Report of settings-section-bring-over, first column of a line
# Means: size of the whole interface
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-menu-zoom = UI scale

# Where: Report of settings-section-bring-over, first column of a line
# Means: the named menu style of the other game
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-menu-theme = Theme

# Where: Report of settings-section-bring-over, first column of a line
# Means: the background colour of that style
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-theme-backdrop = Theme background

# Where: Report of settings-section-bring-over, first column of a line
# Means: the highlight colour of that style; becomes settings-own-highlight-colour here
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-theme-highlight-colour = Theme accent

# Where: Report of settings-section-bring-over, first column of a line
# Means: score bars in one colour each
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-plain-score-bars = Solid score bar colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: everything but the notes is hidden while playing
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hidden-play-overlay = Hide gameplay UI

# Where: Report of settings-section-bring-over, first column of a line
# Means: size of the bar that shows how early or late hits are
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-timing-meter-size = Timing bar size

# Where: Report of settings-section-bring-over, first column of a line
# Means: a counter of performance points (pp) during a song
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-running-points-counter = Live PP counter

# Where: Report of settings-section-bring-over, first column of a line
# Means: shows scores in the newer score system, called ScoreV2
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-second-score-system = ScoreV2 display

# Where: Report of settings-section-bring-over, first column of a line
# Means: a list of top scores shown while playing
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-play-score-board = In-game leaderboard

# Where: Report of settings-section-bring-over, first column of a line
# Means: extra statistics on the screen after a song
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-result-statistics = Results screen stats

# Where: Report of settings-section-bring-over, first column of a line
# Means: performance points (pp) shown in the bar at the top
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-top-bar-points = PP in top bar

# Where: Report of settings-section-bring-over, first column of a line
# Means: messages about new versions of the game
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-update-notices = Update alerts

# Where: Report of settings-section-bring-over, first column of a line
# Means: the other game's limit of pictures per second; here the player uses settings-frame-limit
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-frame-limit = Frame rate cap

# Where: Report of settings-section-bring-over, first column of a line
# Means: a browser drawing option that lowers delay
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-low-delay-drawing = Desynchronized canvas

# Where: Report of settings-section-bring-over, first column of a line
# Means: other players online cannot see the player
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-online-hiding = Hide from online players

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that goes back
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-leave-key = Back key

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that restarts a song
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-retry-key = Retry key

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that pauses
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pause-key = Pause key

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that switches full screen
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-fullscreen-key = Fullscreen key

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that picks the marked item
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-confirm-choice-key = Select key

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that picks a song by chance
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-random-song-key = Random song key

# Where: Report of settings-section-bring-over, first column of a line
# Means: the key that opens the score list
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-score-board-key = Leaderboard key

# Where: Report of settings-section-bring-over, first column of a line
# Means: how visible the song picture is; becomes settings-play-background-darkening
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-song-picture-visibility = Background image

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether songs play their background video
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-video-switch = Video backgrounds

# Where: Report of settings-section-bring-over, first column of a line
# Means: how visible that video is
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-video-visibility = Background video

# Where: Report of settings-section-bring-over, first column of a line
# Means: music volume in the song editor
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-editor-music-volume = Editor music volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: hit sound volume in the song editor
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-editor-hit-volume = Editor hitsound volume

# Where: Report of settings-section-bring-over, first column of a line
# Means: how visible the song picture is in the song editor
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-editor-picture-visibility = Editor background

# Where: Report of settings-section-bring-over, first column of a line
# Means: the older form of the time bar in the song editor
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-editor-old-timeline = Editor classic timeline

# Where: Report of settings-section-bring-over, first column of a line
# Means: the editor steps forward after a note is set
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-editor-auto-advance = Editor move on after placing

# Where: Report of settings-section-bring-over, first column of a line
# Means: which kind of skin the player used
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-skin-kind = Skin

# Where: Report of settings-section-bring-over, first column of a line
# Means: the name of the skin the player used
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-skin-name = Skin name

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of keys
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-key-colour = Key color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the outline of keys
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-key-edge-colour = Key border color

# Where: Report of settings-section-bring-over, first column of a line
# Means: how thick the outline of keys is
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-key-edge-width = Key border thickness

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of a key while pressed
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pressed-key-colour = Pressed key color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outline colour of a pressed key
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pressed-edge-colour = Pressed key border color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of a key under the mouse pointer
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pointed-key-colour = Hovered key color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outline colour of a key under the pointer
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pointed-edge-colour = Hovered key border color

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether letters are drawn on keys
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-key-letters-switch = Key labels

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the letters on keys
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-letter-colour = Label color

# Where: Report of settings-section-bring-over, first column of a line
# Means: letter colour on a pressed key
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pressed-letter-colour = Pressed label color

# Where: Report of settings-section-bring-over, first column of a line
# Means: letter colour on a key under the pointer
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-pointed-letter-colour = Hovered label color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the closing timing shape
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-colour = Approach circle color

# Where: Report of settings-section-bring-over, first column of a line
# Means: line width of the timing shape
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-line-width = Approach circle thickness

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the light around the timing shape
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-light-colour = Approach circle glow

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of a timing shape that is selected
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-ring-selected-colour = Selected approach circle

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of a note that must be held
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hold-note-colour = Hold note color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outline colour of a held note
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hold-edge-colour = Hold note border color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour while the note is being held
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-held-note-colour = Held note color

# Where: Report of settings-section-bring-over, first column of a line
# Means: how see-through held notes are
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hold-note-opacity = Hold note opacity

# Where: Report of settings-section-bring-over, first column of a line
# Means: how thick held notes are drawn
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hold-note-width = Hold note thickness

# Where: Report of settings-section-bring-over, first column of a line
# Means: whether notes pressed at once get their own colour; here it is settings-together-note-colour
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-together-note-switch = Color notes hit together

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-together-ignore-holds
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-together-without-holds = Leave holds out of notes hit together

# Where: Report of settings-section-bring-over, first column of a line
# Means: the colour of notes pressed at once
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-together-note-colour = Color of notes hit together

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the light around such notes
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-together-note-light = Glow of notes hit together

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-beat-rounding
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-beat-rounding = Snap coloring mode

# Where: Report of settings-section-bring-over, first column of a line
# Means: here it is settings-hold-beat-colouring
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-hold-beat-colouring = Snap coloring on holds

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of held notes in beat colouring
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-former-hold-shade = Old snap hold color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of a note being held in beat colouring
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-former-held-shade = Old snap held color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated see-through value of held notes in beat colouring
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-former-hold-opacity = Old snap hold opacity

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated outline colour of keys
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-edge-colour = Old key border color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated letter colour
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-letter-colour = Old label color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated letter size
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-letter-size = Old label size

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated background colour
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-backdrop-colour = Old background color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated key colour
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-key-colour = Old key color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of a pressed key
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-pressed-colour = Old pressed key color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of a key under the pointer
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-pointed-colour = Old hovered key color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of the timing shape
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-ring-colour = Old approach circle color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of held notes
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-hold-colour = Old hold note color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of a note being held
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-held-colour = Old held note color

# Where: Report of settings-section-bring-over, first column of a line
# Means: a colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-colours = Single key colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: a pressed colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-pressed = Single pressed key colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: an outline colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-edges = Single key border colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: a letter colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-letters = Single key label colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: an under-the-pointer colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-pointed = Single hovered key colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: a timing shape colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-rings = Single key approach colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: a held note colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-holds = Single key hold colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: a while-holding colour for each key separately
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-per-key-held = Single key held colors

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of the light of a pressed key
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-old-pressed-light = Old pressed key light

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of an unbroken held note
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-outdated-hold-colour = Old continuous hold color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated colour of an unbroken note being held
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-outdated-held-colour = Old continuous held color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outdated see-through value of an unbroken held note
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-outdated-hold-opacity = Old continuous hold opacity

# Where: Report of settings-section-bring-over, first column of a line
# Means: text size in the parts where the player types running text
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-typed-text-size = Typing text size

# Where: Report of settings-section-bring-over, first column of a line
# Means: empty room inside the edge of that text box
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-text-box-padding = Typing box padding

# Where: Report of settings-section-bring-over, first column of a line
# Means: fill colour of that text box
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-text-box-colour = Typing box color

# Where: Report of settings-section-bring-over, first column of a line
# Means: outline colour of that text box
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-text-box-edge = Typing box border

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of a letter typed correctly
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-right-letter-colour = Typed letter color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of a letter typed wrongly
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-mistyped-letter-colour = Wrong letter color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the letter to type now
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-present-letter-colour = Current letter color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of letters still to come
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-later-letter-colour = Upcoming letter color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the bar that shows the time left
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-countdown-bar-colour = Time bar color

# Where: Report of settings-section-bring-over, first column of a line
# Means: colour of the used-up part of that bar
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-countdown-track-colour = Empty time bar color

# Where: Report of settings-section-bring-over, first column of a line
# Means: the colour for one fraction of a beat
# Room: about 36 letters, one line, fixed-width type, cut off beyond
# $division: 1, 2, 3, 4, 6, 8, 12 or 16
settings-imported-beat-colour = Snap color 1/{ $division }

# Where: Report of settings-section-bring-over, first column of a line
# Means: one keyboard layout the player made
# Room: about 36 letters, one line, fixed-width type, cut off beyond
settings-imported-own-layout = Custom keyboard layout

## Values of sliders

# Where: beside sliders and number fields
# Means: a time in seconds, and the number comes first: a number field takes the value to edit from the start
# Room: about 9 characters with the number
# $value: a number
settings-time-seconds = { $value } s

# Where: beside sliders and number fields
# Means: pixels per second
# Room: about 9 characters with the number
# $value: a number
settings-speed-pixels = { $value } px/s
